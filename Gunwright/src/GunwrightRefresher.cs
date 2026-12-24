using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Gunwright.Config;
using Gunwright.Pricing;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils.Cloners;

namespace Gunwright;

[Injectable(InjectionType.Singleton, TypePriority = OnUpdateOrder.InsuranceCallbacks)]
public class GunwrightRefresher(
    ISptLogger<GunwrightRefresher> logger,
    ProfileHelper profileHelper,
    TradersTable tradersTable,
    ItemHelper itemHelper,
    ICloner cloner,
    ModHelper modHelper)
    : IOnUpdate
{
    private const string TraderRootParentId = "hideout";
    private const int RefreshIntervalSeconds = 30;
    private const int PostPurchaseSuppressMs = 1500;

    private readonly object _assortGate = new();

    private MongoId? _traderId;
    private long _lastPurchaseUnixMs;
    private PresetConfig? _config;
    private GunwrightCatalog? _catalog;

    public void SetTraderId(MongoId traderId)
    {
        _traderId = traderId;
    }

    public string GetTraderIdString()
    {
        return _traderId?.ToString() ?? string.Empty;
    }

    public bool CanRefresh()
    {
        return CurrentUnixMs() - Interlocked.Read(ref _lastPurchaseUnixMs) >= PostPurchaseSuppressMs;
    }

    public void Refresh(MongoId traderId)
    {
        lock (_assortGate)
        {
            if (!tradersTable.TryGetValue(traderId, out _))
            {
                return;
            }

            RefreshCore(traderId);
        }
    }

    public void NotifyTrade()
    {
        Interlocked.Exchange(ref _lastPurchaseUnixMs, CurrentUnixMs());
    }

    public void InitialLoad()
    {
        if (_traderId is null)
        {
            return;
        }

        var traderId = _traderId.Value;

        if (!tradersTable.TryGetValue(traderId, out _))
        {
            logger.Error($"[Gunwright]: Trader {traderId} not found, cannot load presets");
            return;
        }

        lock (_assortGate)
        {
            RefreshCore(traderId);
        }
    }

    public Task<bool> OnUpdateAsync(long secondsSinceLastRun, CancellationToken cancellationToken)
    {
        if (_traderId is null || secondsSinceLastRun < RefreshIntervalSeconds)
        {
            return Task.FromResult(false);
        }

        lock (_assortGate)
        {
            if (CurrentUnixMs() - Interlocked.Read(ref _lastPurchaseUnixMs) < PostPurchaseSuppressMs)
            {
                return Task.FromResult(false);
            }

            RefreshCore(_traderId.Value);
            return Task.FromResult(true);
        }
    }

    private static long CurrentUnixMs()
    {
        return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    // Must be called while holding _assortGate
    private PresetConfig? GetConfig()
    {
        if (_config is not null)
        {
            return _config;
        }

        var pathToMod = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
        _config = modHelper.GetJsonDataFromFile<PresetConfig>(pathToMod, "db/config.json");
        return _config;
    }

    private GunwrightCatalog? GetCatalog()
    {
        if (_catalog is not null)
        {
            return _catalog;
        }

        var pathToMod = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());
        _catalog = modHelper.GetJsonDataFromFile<GunwrightCatalog>(pathToMod, "db/catalog.json");
        return _catalog;
    }

    /// <summary>
    /// Builds a complete new assort off to the side, then swaps it in with a single
    /// reference assignment so readers never see an empty or half-filled assort.
    /// </summary>
    private int RefreshCore(MongoId traderId)
    {
        if (!tradersTable.TryGetValue(traderId, out var traderData))
        {
            logger.Error($"[Gunwright]: Trader {traderId} not found, cannot refresh presets");
            return 0;
        }

        var config = GetConfig();
        var catalog = GetCatalog();
        var priceCalculator = new PresetPriceCalculator(itemHelper, config?.PriceConfig);

        var staging = new Trader
        {
            Assort = new TraderAssort
            {
                Items = [],
                BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>(),
                LoyalLevelItems = new Dictionary<MongoId, int>()
            },
            Base = traderData.Base,
            QuestAssort = traderData.QuestAssort,
            Dialogue = traderData.Dialogue
        };

        var seenWeaponTemplates = new HashSet<MongoId>();
        var includeAmmo = catalog?.DisableAmmo != true;
        if (!includeAmmo)
        {
            logger.Debug("[Gunwright]: Ammo offers are disabled in catalog.json");
        }

        var total = PopulateStaticPresets(
                        staging,
                        config?.GearPresets,
                        priceCalculator,
                        "gear presets",
                        includeArmorOffers: config?.EnableArmorOffers != false)
                    + (config?.EnableArmorOffers == false
                        ? 0
                        : PopulateStaticPresets(staging, config?.ArmorPresets, priceCalculator, "armor presets"))
                    + PopulateGunsmithPresets(
                        staging,
                        config?.WeaponPresets,
                        priceCalculator,
                        seenWeaponTemplates,
                        useGunsmithTaskLoyalty: true)
                    + PopulateGunsmithPresets(staging, catalog?.CustomWeaponPresets, priceCalculator, seenWeaponTemplates)
                    + PopulateGunsmithPresets(staging, catalog?.LowTierWeaponPresets, priceCalculator, seenWeaponTemplates, loyaltyLevel: 2)
                    + PopulateGunsmithPresets(staging, catalog?.MediumTierWeaponPresets, priceCalculator, seenWeaponTemplates, loyaltyLevel: 3)
                    + PopulateGunsmithPresets(staging, catalog?.TopTierWeaponPresets, priceCalculator, seenWeaponTemplates, loyaltyLevel: 4)
                    + PopulateWeaponBuilds(staging, priceCalculator, seenWeaponTemplates)
                    + PopulateCrateOffers(staging, catalog?.CrateOffers)
                    + (includeAmmo
                        ? PopulateAmmoPresets(
                            staging,
                            catalog?.AmmoPresets,
                            priceCalculator,
                            includeHighTierAmmo: config?.EnableHighTierAmmoOffers != false)
                        : 0)
                    + PopulateTarcoinExchange(staging, config?.TarcoinExchange);

        PreserveAmmoPurchaseUsage(traderData.Assort, staging.Assort);

        // Only swap if we actually built something, so a config error never leaves the trader empty
        if (total > 0)
        {
            traderData.Assort = staging.Assort;
        }
        else
        {
            logger.Warning("[Gunwright]: Refresh produced no offers, keeping the previous assort");
        }

        return total;
    }

    private int PopulateWeaponBuilds(
        Trader staging,
        PresetPriceCalculator priceCalculator,
        HashSet<MongoId> seenWeaponTemplates)
    {
        var count = 0;

        foreach (var (_, profile) in profileHelper.GetProfiles())
        {
            var weaponBuilds = profile?.UserBuildData?.WeaponBuilds;
            if (weaponBuilds is null or { Count: 0 })
            {
                continue;
            }

            foreach (var build in weaponBuilds)
            {
                if (build?.Items is null or { Count: 0 })
                {
                    logger.Warning($"[Gunwright]: Skipping build '{build?.Name}' ({build?.Id}) - no items");
                    continue;
                }

                var buildName = build.Name ?? build.Id.ToString();
                var items = cloner.Clone(build.Items);

                if (!TryPreparePreset(items, build.Root, $"build|{build.Id}", buildName, out var rootId))
                {
                    logger.Warning($"[Gunwright]: Failed to add build '{buildName}' ({build.Id}) to assort");
                    continue;
                }

                var rootTemplate = items!.First(item => item.Id == rootId).Template;
                if (seenWeaponTemplates.Contains(rootTemplate))
                {
                    //logger.Warning($"[Gunwright]: Skipping duplicate weapon template '{rootTemplate}' in build '{buildName}'");
                    continue;
                }

                var price = priceCalculator.Compute(items!.Select(i => i.Template));
                if (price.Amount <= 0)
                {
                    logger.Warning($"[Gunwright]: Skipping build '{buildName}' ({build.Id}) - price is 0");
                    continue;
                }

                if (AddToAssort(staging, items!, rootId, price.Amount))
                {
                    seenWeaponTemplates.Add(rootTemplate);
                    logger.Debug(
                        $"[Gunwright]: Added build '{buildName}' ({build.Id}) (price: {price.Amount}₽ [{price.RarityName}])");
                    count++;
                }
            }
        }

        return count;
    }

    private int PopulateStaticPresets(
        Trader staging,
        List<MatchedSet>? sets,
        PresetPriceCalculator priceCalculator,
        string label,
        bool includeArmorOffers = true)
    {
        if (sets is null or { Count: 0 })
        {
            logger.Warning($"[Gunwright]: {label} not found or empty, skipping presets");
            return 0;
        }

        var soldRootTpls = GetSoldRootTemplates(staging);
        var added = 0;

        foreach (var set in sets)
        {
            if (!includeArmorOffers && set?.IsArmor == true)
            {
                continue;
            }

            if (set is null || string.IsNullOrWhiteSpace(set.RootTpl))
            {
                logger.Warning($"[Gunwright]: Skipping {label} entry - null or missing RootTpl");
                continue;
            }

            var rootTemplate = itemHelper.GetItem(set.RootTpl).Value;
            if (rootTemplate is null)
            {
                logger.Warning($"[Gunwright]: Skipping preset '{set.RootTpl}' - tpl not found in item DB");
                continue;
            }

            if (!ValidateAttachments(set, rootTemplate))
            {
                continue;
            }

            if (!soldRootTpls.Add(new MongoId(set.RootTpl)))
            {
                logger.Warning($"[Gunwright]: Skipping preset '{set.RootTpl}' - already sold");
                continue;
            }

            var rootId = StableId($"{label}|{set.RootTpl}|root");
            var items = new List<Item>
            {
                new()
                {
                    Id = rootId,
                    Template = set.RootTpl,
                    ParentId = TraderRootParentId,
                    SlotId = TraderRootParentId,
                    Upd = new Upd
                    {
                        StackObjectsCount = 999,
                        UnlimitedCount = true,
                        BuyRestrictionCurrent = 0
                    }
                }
            };

            var attIndex = 0;
            foreach (var att in set.Attachments ?? [])
            {
                if (att is { Tpl: not null, Slot: not null })
                {
                    items.Add(new Item
                    {
                        Id = StableId($"{label}|{set.RootTpl}|{attIndex++}"),
                        Template = att.Tpl,
                        ParentId = rootId,
                        SlotId = att.Slot,
                        Upd = new Upd()
                    });
                }
            }

            var price = priceCalculator.Compute(items.Select(i => i.Template));
            if (price.Amount <= 0)
            {
                logger.Warning($"[Gunwright]: Skipping preset '{set.RootTpl}' - price is 0");
                continue;
            }

            if (AddToAssort(staging, items, rootId, price.Amount, set.LoyaltyLevel))
            {
                logger.Debug(
                    $"[Gunwright]: Added {label} '{set.RootTpl}' (LL{set.LoyaltyLevel}, price: {price.Amount}₽ [{price.RarityName}], {items.Count} items)");
                added++;
            }
        }

        return added;
    }

    private int PopulateGunsmithPresets(
        Trader staging,
        Dictionary<string, List<Item>>? presets,
        PresetPriceCalculator priceCalculator,
        HashSet<MongoId> seenWeaponTemplates,
        int loyaltyLevel = 1,
        bool useGunsmithTaskLoyalty = false)
    {
        if (presets is null or { Count: 0 })
        {
            //logger.Warning("[Gunwright]: gunsmith weapon presets not found or empty");
            return 0;
        }

        var added = 0;
        IEnumerable<KeyValuePair<string, List<Item>>> orderedPresets = presets;
        if (useGunsmithTaskLoyalty)
        {
            orderedPresets = presets
                .OrderBy(preset => IsCustomBuildName(preset.Key) ? 1 : 0)
                .ThenBy(preset => IsCustomBuildName(preset.Key)
                    ? GetGunsmithTaskLoyaltyLevel(preset.Key)
                    : 0);
        }

        foreach (var (name, presetItems) in orderedPresets)
        {
            var isCustomBuild = IsCustomBuildName(name);
            var presetLoyaltyLevel = useGunsmithTaskLoyalty
                ? GetGunsmithTaskLoyaltyLevel(name)
                : loyaltyLevel;

            if (presetItems is not { Count: > 0 })
            {
                logger.Warning($"[Gunwright]: Skipping weapon preset '{name}' - no items");
                continue;
            }

            // Clone: TryPreparePreset mutates ids/parents/upd, and the config is cached
            var items = cloner.Clone(presetItems);

            if (!TryPreparePreset(items, null, $"gunsmith|{name}", name, out var rootId))
            {
                logger.Warning($"[Gunwright]: Skipping weapon preset '{name}' - invalid item hierarchy");
                continue;
            }

            var rootTemplate = items!.First(item => item.Id == rootId).Template;
            if (!useGunsmithTaskLoyalty || isCustomBuild)
            {
                if (seenWeaponTemplates.Contains(rootTemplate))
                {
                    //logger.Warning($"[Gunwright]: Skipping duplicate weapon template '{rootTemplate}' in preset '{name}'");
                    continue;
                }
            }

            var price = priceCalculator.Compute(items!.Select(i => i.Template));
            if (price.Amount <= 0)
            {
                logger.Warning($"[Gunwright]: Skipping weapon preset '{name}' - price is 0");
                continue;
            }

            if (AddToAssort(staging, items!, rootId, price.Amount, presetLoyaltyLevel))
            {
                seenWeaponTemplates.Add(rootTemplate);
                logger.Debug(
                    $"[Gunwright]: Added weapon preset '{name}' (LL{presetLoyaltyLevel}, price: {price.Amount}₽ [{price.RarityName}], {items!.Count} items)");
                added++;
            }
        }

        return added;
    }

    private static bool IsCustomBuildName(string presetName)
    {
        return presetName.StartsWith("LL1 ", StringComparison.OrdinalIgnoreCase)
               || presetName.StartsWith("LL2 ", StringComparison.OrdinalIgnoreCase)
               || presetName.StartsWith("LL3 ", StringComparison.OrdinalIgnoreCase);
    }

    private static int GetGunsmithTaskLoyaltyLevel(string presetName)
    {
        if (presetName.StartsWith("LL1 ", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }
        if (presetName.StartsWith("LL2 ", StringComparison.OrdinalIgnoreCase))
        {
            return 2;
        }
        if (presetName.StartsWith("LL3 ", StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        const string prefix = "Gunsmith ";
        if (!presetName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        var taskName = presetName.AsSpan(prefix.Length);
        var digitCount = 0;
        while (digitCount < taskName.Length && char.IsDigit(taskName[digitCount]))
        {
            digitCount++;
        }

        if (digitCount == 0 || !int.TryParse(taskName[..digitCount], out var taskNumber))
        {
            return 3;
        }

        return taskNumber switch
        {
            >= 1 and <= 10 => 1,
            >= 11 and <= 20 => 2,
            _ => 3
        };
    }

    private int PopulateTarcoinExchange(Trader staging, TarcoinExchangeConfig? exchange)
    {
        if (exchange is null
            || string.IsNullOrWhiteSpace(exchange.TemplateId)
            || exchange.Roubles <= 0
            || exchange.Dollars <= 0
            || exchange.Euros <= 0
            || exchange.LoyaltyLevel is < 1 or > 4)
        {
            logger.Warning("[Gunwright]: Tarcoin exchange config is missing or invalid");
            return 0;
        }

        // Only the real Tarcoin is moved into the account balance after purchase
        if (new MongoId(exchange.TemplateId) != ItemTpl.MONEY_TARCOIN)
        {
            logger.Warning(
                $"[Gunwright]: Skipping Tarcoin exchange - TemplateId must be the Tarcoin ({ItemTpl.MONEY_TARCOIN})");
            return 0;
        }

        var template = itemHelper.GetItem(exchange.TemplateId).Value;
        if (template is null)
        {
            logger.Warning(
                $"[Gunwright]: Skipping Tarcoin exchange - template '{exchange.TemplateId}' not found");
            return 0;
        }

        var added = 0;
        foreach (var currency in new[]
        {
            new { Name = "rubles", Count = exchange.Roubles, Template = Money.ROUBLES },
            new { Name = "dollars", Count = exchange.Dollars, Template = Money.DOLLARS },
            new { Name = "euros", Count = exchange.Euros, Template = Money.EUROS }
        })
        {
            var itemId = StableId($"tarcoin|{currency.Name}|{exchange.TemplateId}|root");
            if (staging.Assort.BarterScheme.ContainsKey(itemId))
            {
                logger.Warning($"[Gunwright]: Duplicate Tarcoin {currency.Name} offer id, skipping");
                continue;
            }

            var items = new List<Item>
            {
                new()
                {
                    Id = itemId,
                    Template = exchange.TemplateId,
                    ParentId = TraderRootParentId,
                    SlotId = TraderRootParentId,
                    Upd = new Upd
                    {
                        StackObjectsCount = 999999,
                        UnlimitedCount = true,
                        BuyRestrictionCurrent = 0,
                        BuyRestrictionMax = 999999
                    }
                }
            };

            staging.Assort.Items.AddRange(items);
            staging.Assort.BarterScheme[itemId] =
            [
                [new() { Count = currency.Count, Template = currency.Template }]
            ];
            staging.Assort.LoyalLevelItems[itemId] = exchange.LoyaltyLevel;
            added++;
        }

        logger.Success(
            $"[Gunwright]: Added Tarcoin exchange offers (LL{exchange.LoyaltyLevel}: {exchange.Roubles} RUB / {exchange.Dollars} USD / {exchange.Euros} EUR)");
        return added;
    }

    private int PopulateCrateOffers(Trader staging, List<CrateOffer>? offers)
    {
        if (offers is null or { Count: 0 })
        {
            return 0;
        }

        var added = 0;
        foreach (var offer in offers)
        {
            if (string.IsNullOrWhiteSpace(offer.Name)
                || offer.Price <= 0
                || offer.LoyaltyLevel is < 1 or > 4
                || offer.Templates is not { Count: > 0 })
            {
                logger.Warning($"[Gunwright]: Skipping invalid crate offer '{offer.Name}'");
                continue;
            }

            var templates = new List<string>();
            foreach (var templateId in offer.Templates.Distinct(StringComparer.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(templateId) || !itemHelper.GetItem(templateId).Key)
                {
                    logger.Warning(
                        $"[Gunwright]: Skipping unknown crate template '{templateId}' in offer '{offer.Name}'");
                    continue;
                }

                templates.Add(templateId);
            }

            if (templates.Count == 0)
            {
                logger.Warning($"[Gunwright]: Skipping crate offer '{offer.Name}' - no valid crate templates");
                continue;
            }

            var offerId = StableId($"crate|{offer.Name}|root");
            var items = new List<Item>
            {
                new()
                {
                    Id = offerId,
                    Template = templates[0],
                    ParentId = TraderRootParentId,
                    SlotId = TraderRootParentId,
                    Upd = new Upd
                    {
                        StackObjectsCount = 999,
                        UnlimitedCount = true,
                        BuyRestrictionCurrent = 0,
                        Tag = new()
                        {
                            Name = offer.Name,
                            Color = 0
                        }
                    }
                }
            };

            if (AddToAssort(staging, items, offerId, offer.Price, offer.LoyaltyLevel))
            {
                logger.Debug(
                    $"[Gunwright]: Added crate offer '{offer.Name}' (LL{offer.LoyaltyLevel}, price: {offer.Price}₽, {templates.Count} random outcomes)");
                added++;
            }
        }

        return added;
    }

    public bool TryRandomizeCrateOffer(string offerId)
    {
        if (string.IsNullOrWhiteSpace(offerId))
        {
            return false;
        }

        lock (_assortGate)
        {
            if (_traderId is not { } traderId
                || !tradersTable.TryGetValue(traderId, out var traderData))
            {
                return false;
            }

            var offer = GetCatalog()?.CrateOffers?.FirstOrDefault(candidate =>
                string.Equals(
                    StableId($"crate|{candidate.Name}|root").ToString(),
                    offerId,
                    StringComparison.OrdinalIgnoreCase));
            if (offer?.Templates is not { Count: > 0 })
            {
                return false;
            }

            var rootItem = traderData.Assort.Items.FirstOrDefault(item =>
                item.SlotId == TraderRootParentId
                && string.Equals(item.Id.ToString(), offerId, StringComparison.OrdinalIgnoreCase));
            if (rootItem is null)
            {
                return false;
            }

            var validTemplates = offer.Templates
                .Where(templateId => !string.IsNullOrWhiteSpace(templateId) && itemHelper.GetItem(templateId).Key)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (validTemplates.Count == 0)
            {
                logger.Error($"[Gunwright]: Crate offer '{offer.Name}' has no valid templates at purchase time");
                return false;
            }

            var selectedTemplate = validTemplates[Random.Shared.Next(validTemplates.Count)];
            rootItem.Template = selectedTemplate;
            logger.Debug(
                $"[Gunwright]: Selected crate '{selectedTemplate}' from offer '{offer.Name}'");
            return true;
        }
    }

    private int PopulateAmmoPresets(
        Trader staging,
        AmmoPresetTiers? presets,
        PresetPriceCalculator priceCalculator,
        bool includeHighTierAmmo)
    {
        if (presets is null)
        {
            logger.Warning("[Gunwright]: ammo presets not found, skipping ammo offers");
            return 0;
        }

        var added = 0;
        var seenTemplates = new HashSet<MongoId>();
        added += PopulateAmmoTier(staging, presets.Average, priceCalculator, seenTemplates,
            loyaltyLevel: 2, buyRestrictionMax: 300);
        if (includeHighTierAmmo)
        {
            added += PopulateAmmoTier(staging, presets.SecondBest, priceCalculator, seenTemplates,
                loyaltyLevel: 3, buyRestrictionMax: 300);
            added += PopulateAmmoTier(staging, presets.Best, priceCalculator, seenTemplates,
                loyaltyLevel: 4, buyRestrictionMax: 300);
        }
        return added;
    }

    private int PopulateAmmoTier(
        Trader staging,
        List<string>? templates,
        PresetPriceCalculator priceCalculator,
        HashSet<MongoId> seenTemplates,
        int loyaltyLevel,
        int buyRestrictionMax)
    {
        if (templates is null or { Count: 0 })
        {
            return 0;
        }

        var added = 0;
        foreach (var templateId in templates)
        {
            if (string.IsNullOrWhiteSpace(templateId) || !itemHelper.GetItem(templateId).Key)
            {
                logger.Warning($"[Gunwright]: Skipping ammo offer '{templateId}' - template not found");
                continue;
            }

            var template = new MongoId(templateId);
            if (!itemHelper.IsOfBaseclass(template, BaseClasses.AMMO))
            {
                logger.Warning($"[Gunwright]: Skipping ammo offer '{templateId}' - template is not ammunition");
                continue;
            }

            if (!seenTemplates.Add(template))
            {
                logger.Warning($"[Gunwright]: Skipping duplicate ammo offer '{templateId}'");
                continue;
            }

            var price = priceCalculator.Compute(new[] { template });
            if (price.Amount <= 0)
            {
                logger.Warning($"[Gunwright]: Skipping ammo offer '{templateId}' - price is 0");
                continue;
            }

            var offerId = StableId($"ammo|{templateId}");
            var upd = new Upd
            {
                StackObjectsCount = 300,
                UnlimitedCount = true,
                BuyRestrictionCurrent = 0,
                BuyRestrictionMax = buyRestrictionMax
            };

            var items = new List<Item>
            {
                new()
                {
                    Id = offerId,
                    Template = template,
                    ParentId = TraderRootParentId,
                    SlotId = TraderRootParentId,
                    Upd = upd
                }
            };

            if (AddToAssort(staging, items, offerId, price.Amount, loyaltyLevel))
            {
                logger.Debug(
                    $"[Gunwright]: Added ammo '{templateId}' (LL{loyaltyLevel}, unlimited stock, 300 per trader refresh, price: {price.Amount}₽)");
                added++;
            }
        }

        return added;
    }

    private static void PreserveAmmoPurchaseUsage(TraderAssort previousAssort, TraderAssort refreshedAssort)
    {
        var previousAmmoUsage = previousAssort.Items
            .Where(item => item.SlotId == TraderRootParentId && item.Upd?.BuyRestrictionCurrent is not null)
            .ToDictionary(item => item.Id, item => item.Upd!.BuyRestrictionCurrent!.Value);

        foreach (var item in refreshedAssort.Items.Where(item => item.SlotId == TraderRootParentId))
        {
            if (previousAmmoUsage.TryGetValue(item.Id, out var current)
                && item.Upd is not null
                && item.Upd.BuyRestrictionMax is not null)
            {
                item.Upd.BuyRestrictionCurrent = current;
            }
        }
    }

    #region Helpers

    /// <summary>Same key always produces the same 24-char hex id.</summary>
    private static MongoId StableId(string key)
    {
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(key));
        return new MongoId(Convert.ToHexString(hash, 0, 12).ToLowerInvariant());
    }

    public bool IsTarcoinOfferId(string? offerId)
    {
        var templateId = GetConfig()?.TarcoinExchange?.TemplateId;
        if (string.IsNullOrWhiteSpace(templateId) || string.IsNullOrWhiteSpace(offerId))
        {
            return false;
        }

        return string.Equals(templateId, offerId, StringComparison.OrdinalIgnoreCase)
               || GetTarcoinOfferIds(templateId).Any(id =>
                   string.Equals(id.ToString(), offerId, StringComparison.OrdinalIgnoreCase));
    }

    public string? GetTarcoinTemplateId()
    {
        var templateId = GetConfig()?.TarcoinExchange?.TemplateId;
        return string.IsNullOrWhiteSpace(templateId) ? null : templateId;
    }

    private static IEnumerable<MongoId> GetTarcoinOfferIds(string templateId)
    {
        yield return StableId($"tarcoin|rubles|{templateId}|root");
        yield return StableId($"tarcoin|dollars|{templateId}|root");
        yield return StableId($"tarcoin|euros|{templateId}|root");
    }

    private static HashSet<MongoId> GetSoldRootTemplates(Trader staging)
    {
        return staging.Assort.Items
            .Where(i => i.SlotId == TraderRootParentId)
            .Select(i => i.Template)
            .ToHashSet();
    }

    private bool AddToAssort(
        Trader staging,
        List<Item> items,
        MongoId rootId,
        int price,
        int loyaltyLevel = 1)
    {
        if (staging.Assort.BarterScheme.ContainsKey(rootId))
        {
            logger.Warning($"[Gunwright]: Duplicate offer id {rootId}, skipping");
            return false;
        }

        staging.Assort.Items.AddRange(items);
        staging.Assort.BarterScheme[rootId] = [[new() { Count = price, Template = Money.ROUBLES }]];
        staging.Assort.LoyalLevelItems[rootId] = loyaltyLevel;
        return true;
    }

    /// <summary>
    /// Gives every item in the preset a deterministic id derived from <paramref name="key"/>
    /// and its position, and rewires ParentId references. Returns the new root (offer) id.
    /// </summary>
    private static MongoId RemapIds(List<Item> items, Item rootItem, string key)
    {
        var map = new Dictionary<string, MongoId>();
        var rootId = StableId($"{key}|root");
        map[rootItem.Id.ToString()] = rootId;

        for (var i = 0; i < items.Count; i++)
        {
            var old = items[i].Id.ToString();
            if (!map.ContainsKey(old))
            {
                map[old] = StableId($"{key}|{i}");
            }
        }

        foreach (var item in items)
        {
            if (!ReferenceEquals(item, rootItem)
                && item.ParentId is not null
                && map.TryGetValue(item.ParentId.ToString(), out var newParent))
            {
                item.ParentId = newParent;
            }
        }

        foreach (var item in items)
        {
            item.Id = map[item.Id.ToString()];
        }

        return rootId;
    }

    private bool TryPreparePreset(
        List<Item>? items,
        MongoId? knownRootId,
        string key,
        string presetName,
        out MongoId rootId)
    {
        rootId = default;

        if (items is null or { Count: 0 })
        {
            return false;
        }

        var rootItem = ResolveRootItem(items, knownRootId, presetName);
        if (rootItem is null)
        {
            logger.Warning($"[Gunwright]: Skipping '{presetName}' - could not determine root item");
            return false;
        }

        rootId = RemapIds(items, rootItem, key);

        if (!ValidatePresetHierarchy(items, rootId, presetName))
        {
            return false;
        }

        PrepareItemForAssort(rootItem, TraderRootParentId);
        foreach (var part in items)
        {
            part.Upd ??= new Upd();
            part.Upd.SpawnedInSession = itemHelper.IsOfBaseclass(part.Template, BaseClasses.AMMO) ? null : true;
            NormalizeDurability(part);
        }

        return true;
    }

    private Item? ResolveRootItem(List<Item> items, MongoId? knownRootId, string presetName)
    {
        if (knownRootId is { IsEmpty: false } id)
        {
            var match = items.FirstOrDefault(i => i.Id.Equals(id));
            if (match is not null)
            {
                return match;
            }

            logger.Warning(
                $"[Gunwright]: Preset '{presetName}' - declared root '{id}' not found among its items, falling back to first item");
        }

        return items.FirstOrDefault();
    }

    private void PrepareItemForAssort(Item item, string parentId)
    {
        item.ParentId = parentId;
        item.SlotId = parentId;
        item.Upd ??= new Upd();
        item.Upd.StackObjectsCount = 999;
        item.Upd.UnlimitedCount = true;
        item.Upd.BuyRestrictionCurrent = 0;
    }

    private bool ValidateAttachments(MatchedSet set, TemplateItem rootTemplate)
    {
        var attachments = set.Attachments;
        if (attachments is null or { Count: 0 })
        {
            return true;
        }

        foreach (var att in attachments)
        {
            if (att is null || string.IsNullOrWhiteSpace(att.Tpl) || string.IsNullOrWhiteSpace(att.Slot))
            {
                logger.Warning($"[Gunwright]: Skipping preset '{set.RootTpl}' - malformed attachment entry");
                return false;
            }

            if (!itemHelper.GetItem(att.Tpl).Key)
            {
                logger.Warning($"[Gunwright]: Skipping preset '{set.RootTpl}' - attachment tpl '{att.Tpl}' not found");
                return false;
            }

            if (rootTemplate.Properties?.Slots?.Any(s => s.Name == att.Slot) != true)
            {
                logger.Warning($"[Gunwright]: Skipping preset '{set.RootTpl}' - slot '{att.Slot}' not declared on root template");
                return false;
            }
        }

        return true;
    }

    private bool ValidatePresetHierarchy(List<Item> items, MongoId rootId, string presetName)
    {
        var itemsById = items.ToDictionary(i => i.Id.ToString());

        foreach (var child in items)
        {
            if ((MongoId)child.Id == default || child.ParentId is null)
            {
                continue;
            }

            if ((MongoId)child.Id == rootId)
            {
                continue;
            }

            if (!itemsById.TryGetValue(child.ParentId.ToString(), out var parent))
            {
                logger.Warning($"[Gunwright]: Skipping '{presetName}' - item '{child.Template}' has parent '{child.ParentId}' not found in preset tree");
                return false;
            }

            if (!itemHelper.GetItem(child.Template).Key)
            {
                logger.Warning($"[Gunwright]: Skipping '{presetName}' - item tpl '{child.Template}' not found in item DB");
                return false;
            }

            var parentProps = itemHelper.GetItem(parent.Template).Value?.Properties;
            var slotDeclared = parentProps?.Slots?.Any(s => s.Name == child.SlotId) == true
                               || parentProps?.Cartridges?.Any(s => s.Name == child.SlotId) == true
                               || parentProps?.Chambers?.Any(s => s.Name == child.SlotId) == true;

            if (!slotDeclared)
            {
                logger.Warning($"[Gunwright]: Skipping '{presetName}' - slot '{child.SlotId}' (item '{child.Template}') not declared on parent '{parent.Template}'");
                return false;
            }
        }

        return true;
    }

    private void NormalizeDurability(Item item)
    {
        if (item.Upd?.Repairable is null)
        {
            return;
        }

        var maxDurability = itemHelper.GetItem(item.Template).Value?.Properties?.MaxDurability;
        if (maxDurability is null or <= 0)
        {
            return;
        }

        item.Upd.Repairable.MaxDurability = maxDurability;
        item.Upd.Repairable.Durability = maxDurability;
    }

    #endregion
}
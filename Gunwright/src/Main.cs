using System.Reflection;
using Gunwright.Config;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Utils.Cloners;

namespace Gunwright;

[Injectable(TypePriority = OnLoadOrder.PostLoad + 1)]
public class Main(
    ISptLogger<Main> logger,
    ModHelper modHelper,
    GunwrightRefresher refresher,
    InventoryHelper inventoryHelper,
    ICloner cloner
)
    : IOnLoad
{
    private const string CommonGearLootTemplate = "6658876e146af22739040fad";
    private const string RareGearLootTemplate = "665730fa4de4820934746c48";
    private const string EpicGearLootTemplate = "6658291eefd94e2d665b14a4";
    private const string CommonSupplyLootTemplate = "6658892e6e007c6f33662002";

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        var pathToMod = modHelper.GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly());

        var config = modHelper.GetJsonDataFromFile<PresetConfig>(pathToMod, "db/config.json");
        var traderBase = config?.Base;
        if (traderBase is null)
        {
            logger.Error("[Gunwright]: db/config.json not found or missing Base, aborting preset population");
            return Task.CompletedTask;
        }

        var catalog = modHelper.GetJsonDataFromFile<GunwrightCatalog>(pathToMod, "db/catalog.json");
        RegisterCrateLoot(catalog?.CrateOffers);

        refresher.SetTraderId(traderBase.Id);
        refresher.InitialLoad();

        return Task.CompletedTask;
    }

    private void RegisterCrateLoot(List<CrateOffer>? offers)
    {
        if (offers is null or { Count: 0 })
        {
            return;
        }

        var randomLootContainers = inventoryHelper.GetInventoryConfig().RandomLootContainers;
        if (randomLootContainers is null)
        {
            logger.Error("[Gunwright]: SPT random loot container config is missing; crate contents cannot be registered");
            return;
        }

        foreach (var offer in offers)
        {
            var configuredTemplate = offer.Templates.FirstOrDefault(template =>
                HasUsableRewards(randomLootContainers, template));
            var fallbackTemplate = GetFallbackLootTemplate(offer.Name, configuredTemplate);
            if (fallbackTemplate is null
                || !randomLootContainers.TryGetValue(new MongoId(fallbackTemplate), out var fallbackRewards)
                || !HasUsableRewards(fallbackRewards))
            {
                logger.Error(
                    $"[Gunwright]: No usable SPT loot profile is available for crate offer '{offer.Name}'");
                continue;
            }

            foreach (var template in offer.Templates.Distinct(StringComparer.Ordinal))
            {
                var templateId = new MongoId(template);
                if (randomLootContainers.TryGetValue(templateId, out var existingRewards)
                    && HasUsableRewards(existingRewards))
                {
                    continue;
                }

                var rewards = cloner.Clone(fallbackRewards);
                if (rewards is null)
                {
                    logger.Error(
                        $"[Gunwright]: Could not clone loot profile for crate template '{template}'");
                    continue;
                }

                randomLootContainers[templateId] = rewards;
                logger.Debug(
                    $"[Gunwright]: Registered fallback loot profile '{fallbackTemplate}' for crate template '{template}'");
            }
        }
    }

    private static string? GetFallbackLootTemplate(
        string offerName,
        string? configuredTemplate)
    {
        return offerName switch
        {
            "Locked equipment crate (Common)" or "Plastic Gear Crate" => CommonGearLootTemplate,
            "Locked equipment crate (Rare)" => RareGearLootTemplate,
            "Locked equipment crate (Epic)" or "Locked equipment crate (BattlePass 0)" => EpicGearLootTemplate,
            "Locked supply crate (Common)" => CommonSupplyLootTemplate,
            "Wooden Gear Crate" or "Black Division Gear Crate" =>
                configuredTemplate ?? RareGearLootTemplate,
            _ => null
        };
    }

    private static bool HasUsableRewards(
        Dictionary<MongoId, RewardDetails> randomLootContainers,
        string template)
    {
        return randomLootContainers.TryGetValue(new MongoId(template), out var rewards)
               && HasUsableRewards(rewards);
    }

    private static bool HasUsableRewards(RewardDetails rewards)
    {
        return (rewards.RewardCount > 0 && rewards.RewardTplPool is { Count: > 0 })
               || rewards.RewardGroups is { Count: > 0 }
               || rewards.GuaranteedItems is { Count: > 0 };
    }
}

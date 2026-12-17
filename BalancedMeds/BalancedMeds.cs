using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using System.Text.Json.Nodes;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables.Globals;

namespace BalancedMeds;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.deadwolf.spt.balancedmeds";
    public string Name { get; init; } = "BalancedMeds";
    public string Author { get; init; } = "DeadW0Lf";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("2.0.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~5.0.0");
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; } = "https://github.com/Niharkanta1/TarkovMods4.0";
    public bool? IsBundleMod { get; init; } = false;
    public string? License { get; init; } = "MIT";
    public bool HasPrepatcher { get; init; } = false;
}

[Injectable(TypePriority = OnLoadOrder.PostLoad + 1)]
public class BalancedMeds(ISptLogger<BalancedMeds> logger, TemplateTable templateTable, GlobalTable globalTable) : IOnLoad
{
    Dictionary<MongoId, TemplateItem> itemsDb = null!;
    Dictionary<string, List<StimulatorBuff>> globalBuffs = null!;

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        //logger.LogWithColor("[BalancedMeds] Loading BalancedMeds Mod...", Spectre.Console.Color.Green);
        itemsDb = templateTable.Items;
        //logger.Info("[BalancedMeds] Items DB " + itemsDb.Count);

        // Load all configs
        var drugConfig = LoadJson("user/mods/BalancedMeds/config/drugs.json");
        var medicalConfig = LoadJson("user/mods/BalancedMeds/config/medicals.json");
        var medkitConfig = LoadJson("user/mods/BalancedMeds/config/medkits.json");
        var stimulatorConfig = LoadJson("user/mods/BalancedMeds/config/stimulators.json");

        int count = UpdateDrugConfigData(drugConfig, itemsDb);
        count += UpdateMedicalConfigData(medicalConfig, itemsDb);
        count += UpdateMedkitConfigData(medkitConfig, itemsDb);

        globalBuffs = globalTable.Configuration.Health.Effects.Stimulator.Buffs;
        UpdateStimulatorConfigData(stimulatorConfig, globalBuffs, itemsDb);
        logger.LogWithColor($"[BalancedMeds] Loading BalancedMeds Mod Completed. with {count} updates", Spectre.Console.Color.Green);
        return Task.CompletedTask;
    }

    private int UpdateDrugConfigData(JsonObject drugConfig, Dictionary<MongoId, TemplateItem> itemsDb)
    {
        int count = 0;
        foreach (var entry in drugConfig)
        {
            string medicationId = entry.Key;
            JsonObject drugData = entry.Value!.AsObject();
            string name = drugData["name"]!.ToString();
            //logger.Info($"[BalancedMeds] Processing Drugs: {medicationId} - {name}");
            if (itemsDb.TryGetValue(medicationId, out TemplateItem item))
            {
                TemplateItemProperties itemProps = item.Properties;
                itemProps.MedUseTime = (double)drugData["medUseTime"];
                itemProps.MaxHpResource = (int)drugData["MaxHpResource"];
                itemProps.HpResourceRate = (double)drugData["hpResourceRate"];

                JsonObject damageEffectData = drugData["effects_damage"]!.AsObject();
                ApplyDamageEffects(damageEffectData, "Pain", DamageEffectType.Pain, itemProps.EffectsDamage);
                ApplyDamageEffects(damageEffectData, "Intoxication", DamageEffectType.Intoxication, itemProps.EffectsDamage);
                ApplyDamageEffects(damageEffectData, "Contusion", DamageEffectType.Contusion, itemProps.EffectsDamage);
                ApplyDamageEffects(damageEffectData, "RadExposure", DamageEffectType.RadExposure, itemProps.EffectsDamage);

                JsonObject healthEffectData = drugData["effects_health"]!.AsObject();
                ApplyHealthEffects(healthEffectData, "Energy", HealthFactor.Energy, itemProps.EffectsHealth);
                ApplyHealthEffects(healthEffectData, "Hydration", HealthFactor.Hydration, itemProps.EffectsHealth);
                count++;
            }
        }
        return count;
    }

    private int UpdateMedicalConfigData(JsonObject medicalConfig, Dictionary<MongoId, TemplateItem> itemsDb)
    {
        int count = 0;
        foreach (var entry in medicalConfig)
        {
            string medicationId = entry.Key;
            JsonObject medicalData = entry.Value!.AsObject();
            string name = medicalData["name"]!.ToString();
            //logger.Info($"[BalancedMeds] Processing Medicals: {medicationId} - {name}");
            if (itemsDb.TryGetValue(medicationId, out TemplateItem item))
            {
                TemplateItemProperties itemProps = item.Properties;
                itemProps.MedUseTime = (double)medicalData["medUseTime"];
                itemProps.MaxHpResource = (int)medicalData["MaxHpResource"];
                itemProps.HpResourceRate = (double)medicalData["hpResourceRate"];

                JsonObject damageEffectData = medicalData["effects_damage"]!.AsObject();
                ApplyDamageEffects(damageEffectData, "LightBleeding", DamageEffectType.LightBleeding, itemProps.EffectsDamage);
                ApplyDamageEffects(damageEffectData, "DestroyedPart", DamageEffectType.DestroyedPart, itemProps.EffectsDamage);
                ApplyDamageEffects(damageEffectData, "Fracture", DamageEffectType.Fracture, itemProps.EffectsDamage);
                ApplyDamageEffects(damageEffectData, "HeavyBleeding", DamageEffectType.HeavyBleeding, itemProps.EffectsDamage);
                count++;
            }
        }
        return count;
    }

    private int UpdateMedkitConfigData(JsonObject medkitConfig, Dictionary<MongoId, TemplateItem> itemsDb)
    {
        int count = 0;
        foreach (var entry in medkitConfig)
        {
            string medicationId = entry.Key;
            JsonObject medkitData = entry.Value!.AsObject();
            string name = medkitData["name"]!.ToString();
            //logger.Info($"[BalancedMeds] Processing Medkits: {medicationId} - {name}");
            if (itemsDb.TryGetValue(medicationId, out TemplateItem item))
            {
                TemplateItemProperties itemProps = item.Properties;
                itemProps.MedUseTime = (double)medkitData["medUseTime"];
                itemProps.MaxHpResource = (int)medkitData["MaxHpResource"];
                itemProps.HpResourceRate = (double)medkitData["hpResourceRate"];

                JsonObject damageEffectData = medkitData["effects_damage"]!.AsObject();
                ApplyDamageEffects(damageEffectData, "LightBleeding", DamageEffectType.LightBleeding, itemProps.EffectsDamage);
                ApplyDamageEffects(damageEffectData, "Contusion", DamageEffectType.Contusion, itemProps.EffectsDamage);
                ApplyDamageEffects(damageEffectData, "RadExposure", DamageEffectType.RadExposure, itemProps.EffectsDamage);
                ApplyDamageEffects(damageEffectData, "Fracture", DamageEffectType.Fracture, itemProps.EffectsDamage);
                ApplyDamageEffects(damageEffectData, "HeavyBleeding", DamageEffectType.HeavyBleeding, itemProps.EffectsDamage);
                count++;
            }
        }
        return count;
    }

    private void UpdateStimulatorConfigData(JsonObject stimulatorConfig,
        Dictionary<string, List<StimulatorBuff>> globalBuffs, Dictionary<MongoId, TemplateItem> itemsDb)
    {
        foreach (var entry in stimulatorConfig)
        {
            string stimulatorId = entry.Key;
            JsonObject stimData = entry.Value!.AsObject();
            string name = stimData["name"]!.ToString();
            //logger.Info($"[BalancedMeds] Processing Stimulators: {stimulatorId} - {name}");
            string buffName = stimData["buffName"]!.ToString();
            if (itemsDb.TryGetValue(stimulatorId, out TemplateItem item))
            {
                TemplateItemProperties itemProps = item.Properties;
                itemProps.MedUseTime = (double)stimData["medUseTime"];
                itemProps.MaxHpResource = (int)stimData["MaxHpResource"];
                itemProps.HpResourceRate = (double)stimData["hpResourceRate"];
                JsonArray buffEffectArray = stimData["effects_buffs"]!.AsArray();
                //logger.Info($"[BalancedMeds] Processing Stimulator Buffs: {buffName} - Effects Count: {(buffEffectArray != null ? buffEffectArray.Count : 0)}");
                if (itemProps.StimulatorBuffs != null && buffEffectArray != null)
                {
                    var newBuffs = BuildBuffList(buffEffectArray);
                    this.globalBuffs[buffName] = newBuffs;
                }
            }
        }
    }

    private List<StimulatorBuff> BuildBuffList(JsonArray buffArray)
    {
        List<StimulatorBuff> list = [];

        foreach (JsonNode? node in buffArray)
        {
            JsonObject obj = node!.AsObject();

            StimulatorBuff buff = new()
            {
                BuffType = (string)obj["BuffType"]!,
                Chance = (float?)obj["Chance"] ?? 1,
                Delay = (int?)obj["Delay"] ?? 0,
                Duration = (int?)obj["Duration"] ?? 0,
                Value = (float?)obj["Value"] ?? 0,
                AbsoluteValue = (bool?)obj["AbsoluteValue"] ?? false,
                SkillName = (string?)obj["SkillName"] ?? ""
            };

            list.Add(buff);
        }

        return list;
    }

    private void ApplyDamageEffects(JsonObject effectData, string effectName,
        DamageEffectType effectType, Dictionary<DamageEffectType,
        EffectsDamageProperties> effectDamage)
    {
        if (effectData == null || effectData[effectName] == null) return;
        JsonObject data = effectData[effectName]!.AsObject();
        if (data == null) return;
        //logger.Info($"[BalancedMeds] Applying Damage Effect: {(effectData != null ? effectData.ToJsonString() : "")} type: {effectName}");
        if (data != null && effectDamage != null &&
            effectDamage.TryGetValue(effectType, out EffectsDamageProperties effectProperties) &&
            effectProperties != null)
        {
            effectProperties.Delay = (double)data["delay"];
            effectProperties.Duration = (double)data["duration"];
            effectProperties.FadeOut = (double)data["fadeOut"];
            if (effectType == DamageEffectType.DestroyedPart)
            {
                effectProperties.HealthPenaltyMin = (double)data["healthPenaltyMin"];
                effectProperties.HealthPenaltyMax = (double)data["healthPenaltyMax"];
            }
        }
    }

    private void ApplyHealthEffects(JsonObject effectData, string effectName,
        HealthFactor healthFactor, Dictionary<HealthFactor,
        EffectsHealthProperties> effectHealth)
    {
        if (effectData == null || effectData[effectName] == null) return;
        JsonObject data = effectData[effectName]!.AsObject();
        if (data == null) return;
        //logger.Info($"[BalancedMeds] Applying Health Effect: {(effectData != null ? effectData.ToJsonString() : "")}  type: {effectName}");
        if (data != null && effectHealth != null &&
            effectHealth.TryGetValue(healthFactor, out EffectsHealthProperties effectProperties) &&
            effectProperties != null)
        {
            effectProperties.Value = (double)data["value"];
        }
    }

    private JsonObject LoadJson(string relativePath)
    {
        string fullPath = System.IO.Path.Combine(AppContext.BaseDirectory, relativePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"[BalancedMeds] Config file missing: {fullPath}");
        }
        string json = File.ReadAllText(fullPath);
        return JsonNode.Parse(json)!.AsObject();
    }
}

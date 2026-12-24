using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace Gunwright.Config;

public class MatchedSet
{
    public string? RootTpl { get; set; }
    public List<AttachmentRef>? Attachments { get; set; }
    public int LoyaltyLevel { get; set; } = 1;
    public bool IsArmor { get; set; }
}

public class AttachmentRef
{
    public string? Slot { get; set; }
    public string? Tpl { get; set; }
}

public class PresetConfig
{
    public TraderBase? Base { get; set; }
    public Pricing.PriceConfig? PriceConfig { get; set; }
    public TarcoinExchangeConfig? TarcoinExchange { get; set; }
    public bool EnableArmorOffers { get; set; } = true;
    public bool EnableHighTierAmmoOffers { get; set; } = true;
    public List<MatchedSet>? GearPresets { get; set; }
    public List<MatchedSet>? ArmorPresets { get; set; }
    public Dictionary<string, List<Item>>? WeaponPresets { get; set; }
}

public class TarcoinExchangeConfig
{
    public string TemplateId { get; set; } = string.Empty;
    public int Roubles { get; set; } = 2000;
    public int Dollars { get; set; } = 10;
    public int Euros { get; set; } = 9;
    public int LoyaltyLevel { get; set; } = 1;
}

public class GunwrightCatalog
{
    [JsonPropertyName("disableAmmo")]
    public bool DisableAmmo { get; set; } = true;
    public List<CrateOffer>? CrateOffers { get; set; }
    public Dictionary<string, List<Item>>? CustomWeaponPresets { get; set; }
    public Dictionary<string, List<Item>>? LowTierWeaponPresets { get; set; }
    public Dictionary<string, List<Item>>? MediumTierWeaponPresets { get; set; }
    public Dictionary<string, List<Item>>? TopTierWeaponPresets { get; set; }
    public AmmoPresetTiers? AmmoPresets { get; set; }
}

public class CrateOffer
{
    public string Name { get; set; } = string.Empty;
    public int LoyaltyLevel { get; set; } = 1;
    public int Price { get; set; }
    public List<string> Templates { get; set; } = [];
}

public class AmmoPresetTiers
{
    public List<string>? Best { get; set; }
    public List<string>? SecondBest { get; set; }
    public List<string>? Average { get; set; }
}

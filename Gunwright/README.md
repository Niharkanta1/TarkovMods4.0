# Gunwright

A server-side mod for SPT 5.0: a trader that sells your own weapon builds, curated weapon builds, ammunition, and ready-made headgear, armor, rig and plate presets.

## Requirements

- [SPT 5.0](https://sp-tarkov.com)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (build only)

## Install

- Download the zip from the [latest release](https://github.com/DeadWolf/SPTarkov.Gunwright/releases/latest) and extract it into your server root (it contains the `SPT_Runtime` tree), or
- Copy only the `Gunwright` folder into `<server root>\SPT_Runtime\user\mods\`

Start the server. Weapon builds saved in-game show up at the trader within ~30 seconds.

## Presets

Headgear, armor, rig, plate and weapon presets live in `user\mods\Gunwright\db\` as plain JSON — edit and restart the server, no rebuild needed. The curated weapon builds and ammo tiers are in `catalog.json`.

```json
[
  {
    "RootTpl": "5b40e2bc5acfc40016388216",
    "Attachments": [
      { "Slot": "Helmet_top", "Tpl": "657112234269e9a568089eac" }
    ]
  }
]
```

- `RootTpl`: the `_tpl` of the sold item; an empty `Attachments` list sells it as a plain item
- `Attachments`: children pre-installed on the root, `Slot` must match one of its slot names
- `LoyaltyLevel`: unlock level for this offer (defaults to level 1)
- `IsArmor`: marks a gear preset as armor/helmet so `EnableArmorOffers` can hide it
- Keys are case-sensitive (`RootTpl`, `Attachments`, `Slot`, `Tpl`)

Prices are automatic: for each item, the average of its handbook and ragfair baseline price is summed over the preset to get a raw value, then a rarity-based multiplier is applied. Weapon and gear presets have unlimited stock; ammunition stock follows its loyalty tier.

## Ammunition and loyalty

The trader has four loyalty levels. The minimum sales sums are 0, 500,000, 1,500,000, and 3,000,000 roubles for levels 1 through 4. In `catalog.json`, `AmmoPresets.Best` is offered at level 4 with a 300-round stock and purchase limit; `SecondBest` is offered at level 3 with a 500-round stock and purchase limit; `Average` is unlimited at level 2. Ammo prices use the configured automatic price calculation.

Weapon presets in `config.json` follow their Gunsmith task number: Gunsmith 01–10 unlock at LL1, 11–20 at LL2, and 21 onward at LL3. Other named task presets, such as Gunsmith Friend and Test Drive, unlock at LL3.

The catalog includes all listed rounds available in the SPT 5 item database. Rounds not present in the database are skipped rather than synthesized.

Curated weapon builds are also unlocked by loyalty:

- `LowTierWeaponPresets` (level 2): AKS-74U, UMP-45, OP-SKS, PP-9 Klin, MP5K, MP9-N, MP-153, VPO-215, ADAR, Vepr Hunter, RFB, SV-98, and AK-103.
- `MediumTierWeaponPresets` (level 3): AUG A3 M1, AK-74N, MPX, Benelli M3, M1A, AA-12, AXMC, DVL-10, and RSASS.
- `TopTierWeaponPresets` (level 4): MDR 7.62, Mk47, MCX-SPEAR, Vector .45, MP7A2, MCX .300 Blackout, HK 416A5, AS VAL, RD-704, SR-25, and M4A1.

Each weapon has three distinct builds at the same loyalty level. Builds use compatible SPT 5 item slots; grenade launchers are excluded, and magazines are limited to a two-cell footprint. Top-tier builds include a foregrip, an optic, a tactical device, and an upgraded stock where the weapon supports them. Prices remain automatic, so their exact totals depend on the server's item prices and `PriceConfig`.

Gunsmith 25 and Test Drive 4 are not offered because their weapons only support 2x2 magazines, which exceed the magazine-size limit.

Armor and helmet offers are tiered as well. LL2 adds 6B13 and 6B3TM-01M armor plus an SSh-68; LL3 adds an ANA M1, TC-2001, and Caiman kit; LL4 adds Zhuk, Bagariy, and a FAST MT kit. Existing high-class armor presets and plates are now LL3, and compatible plates are included in the carrier builds.

`EnableArmorOffers` and `EnableHighTierAmmoOffers` in `db/config.json` let you tune the assort independently. Set `EnableArmorOffers` to `false` to hide armor and helmet offers while keeping non-armor headsets; set `EnableHighTierAmmoOffers` to `false` to hide LL3 second-best and LL4 best ammo while retaining unlimited LL2 average ammo. Both settings default to `true`.

## Pricing

`PriceConfig` in `db/config.json` controls the multiplier applied on top of each preset's raw value:

```json
"PriceConfig": {
  "DefaultMultiplier": 1.0,
  "RarityTiers": [
    { "Name": "Common", "MinValue": 0, "Multiplier": 1.0 },
    { "Name": "Uncommon", "MinValue": 100000, "Multiplier": 0.95 },
    { "Name": "Rare", "MinValue": 300000, "Multiplier": 0.9 },
    { "Name": "Epic", "MinValue": 600000, "Multiplier": 0.85 },
    { "Name": "Legendary", "MinValue": 1000000, "Multiplier": 0.8 }
  ]
}
```

- `RarityTiers`: each preset's raw value is bucketed into the highest tier whose `MinValue` it meets or exceeds, and that tier's `Multiplier` is applied. Tiers may be listed in any order - they're sorted by `MinValue` internally.
- `DefaultMultiplier`: used when no tier applies (empty/missing `RarityTiers`, or the raw value is below every tier's `MinValue`).
- Edit and restart the server; no rebuild needed.

## Build

Double-click `build.bat`, or run:

```powershell
dotnet build SPTarkov.Gunwright.sln -c Release
```

Output goes to `Build\Release\SPT_Runtime\user\mods\Gunwright`. A Release build also packages a ready-to-ship `Build\Gunwright.zip` containing the `SPT_Runtime` tree (DLL, PDB and `db` config files) - extract it straight into your server root.

## License

[MIT](https://mit-license.org/)

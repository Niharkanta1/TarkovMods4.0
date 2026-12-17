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

Prices are automatic: for each item, the average of its handbook and ragfair baseline price is summed over the preset to get a raw value, then a rarity-based multiplier is applied. Weapon and gear presets have unlimited stock; ammo availability and purchase limits are controlled separately.

## Ammunition and loyalty

The trader has four loyalty levels. The minimum sales sums are 0, 500,000, 1,500,000, and 3,000,000 roubles for levels 1 through 4. Ammo is disabled by default with `"disableAmmo": true` in `catalog.json`. Set it to `false` to enable unlimited stock with a 300-round purchase cap per ammo type; the cap is retained during background assort rebuilds and follows the game's trader restock. Ammo prices use the configured automatic price calculation. When enabled, `AmmoPresets.Best` is LL4, `SecondBest` is LL3, and `Average` is LL2.

Weapon presets in `config.json` include the original Gunsmith task offers and custom builds. Gunsmith 01–10 unlock at LL1, 11–20 at LL2, and 21 onward at LL3. Other named task presets, such as Gunsmith Friend and Test Drive, unlock at LL3. The trader response removes offers above the player's current loyalty level. Custom builds that duplicate a weapon template already offered are skipped, while the original Gunsmith task offers are retained.

The catalog includes all listed rounds available in the SPT 5 item database. Rounds not present in the database are skipped rather than synthesized.

`CrateOffers` in `catalog.json` adds one trader row per crate category, with the configured loyalty level and fixed rouble price. When that offer is purchased, Gunwright selects one valid template from its `Templates` list for the delivered crate. A single-template offer always delivers that template. At startup, missing SPT random-loot profiles are filled from a matching crate tier so every offered crate can be opened; existing per-template profiles are preserved.

The 72 custom weapon builds imported from `sample.json` are in `WeaponPresets` alongside the original task offers. Their `LL1`, `LL2`, or `LL3` name prefix selects loyalty level 1, 2, or 3. Each custom build's name is also stored as the weapon's item tag. To avoid duplicate-looking trader rows, the original task offers take priority, then only one custom build per weapon template is offered; the lowest-loyalty custom build wins. The previous curated tier build groups are not offered.

Each offer uses the custom attachment hierarchy exactly as supplied in `sample.json`. Prices remain automatic and depend on the server's item prices and `PriceConfig`.

Armor and helmet offers are tiered as well. LL2 adds 6B13 and 6B3TM-01M armor plus an SSh-68; LL3 adds an ANA M1, TC-2001, and Caiman kit; LL4 adds Zhuk, Bagariy, and a FAST MT kit. Existing high-class armor presets and plates are now LL3, and compatible plates are included in the carrier builds.

`EnableArmorOffers` and `EnableHighTierAmmoOffers` in `db/config.json` let you tune the assort independently. Set `EnableArmorOffers` to `false` to hide armor and helmet offers while keeping non-armor headsets; when ammo is enabled, set `EnableHighTierAmmoOffers` to `false` to hide LL3 second-best and LL4 best ammo while retaining LL2 average ammo. Both settings default to `true`.

Gunwright's trader repair service is enabled in `Base.repair`. It uses roubles with a `currency_coefficient` of `0.5` and a `quality` of `0.99`. SPT uses `quality` as a multiplier for durability loss during repair, not as the percentage of condition restored.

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

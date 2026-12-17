# BetterAttachments

BetterAttachments improves ergonomics and recoil values on supported weapon attachments in SPT 5.0. It also improves supported attachments that are not listed in the configuration, which helps cover new items and attachments added by other mods.

## Installation

1. Build the Release package or download a release ZIP.
2. Extract the ZIP into the SPT installation directory, keeping the `SPT_Runtime` folder.
3. Confirm the mod files are under `SPT_Runtime\user\mods\BetterAttachments`.

The mod loads its settings from `SPT_Runtime\user\mods\BetterAttachments\config\config.json`.

## Configuration

The top-level Boolean settings enable or disable improvements by attachment type:

- `betterForegrips`
- `betterSights`
- `betterMuzzles`
- `betterMuzzleRecoil`
- `betterSuppressors`
- `betterSuppressorRecoil`
- `betterSuppressorHeating`
- `betterTacticals`
- `betterStocks`
- `betterPistolGrips`
- `betterHandGuards`
- `betterMagazines`

`betterMagazines` defaults to `true`. Magazine improvements have independent settings, each defaulting to `50` and accepting values from `0` to `100`:

- `magazineErgonomicsImprovementPercent` improves ergonomics by increasing its value.
- `magazineLoadUnloadSpeedImprovementPercent` improves `LoadUnloadModifier` by subtracting percentage points.
- `magazineCheckTimeImprovementPercent` improves `CheckTimeModifier` by subtracting percentage points.

More negative time modifiers mean faster actions. Set any setting to `0` to disable only that improvement. Existing configs using `magazineImprovementPercent` continue to use that value for all three settings unless an individual setting is specified.

`missingAttachmentImprovementPercent` sets the percentage adjustment for supported attachments that are not present in the `value` object. It defaults to `10` and must be between `0` and `100`; set it to `0` to disable these automatic improvements. Positive ergonomics values are increased, while recoil values are improved in the reducing direction (more negative for negative values and closer to zero for positive values).

Entries in `value` are keyed by item template ID and use explicit `ergonomics_updated` and `recoil_updated` values. These explicit values take precedence over automatic percentage adjustments. Supported attachment types include foregrips, sights, muzzle devices, suppressors, tactical devices, stocks, handguards, pistol grips, and magazines.

## Building

Use the .NET 10 SDK:

```powershell
dotnet build -c Release
```

The build writes the mod under `bin\Release\SPT_Runtime` and creates a versioned archive in `dist`. The ZIP name is generated from the `<Version>` in `BetterAttachments.csproj`, with dots replaced by hyphens; for example, version `1.1.0` produces `dist\BetterAttachments_v1-1-0.zip`. The archive retains the `SPT_Runtime` folder at its root.

# Tarkov Item Stats: With Mod vs. Without Mod

| Item Name | Stat | With Mod (After) | Without Mod (Before) | Mod Impact (`With Mod − Without Mod`) |
| :--- | :--- | :--- | :--- | :--- |
| **M1895/MXLR Ranger Point Precision aluminum stock (FDE)** | Ergonomics<br>Recoil | +6.6<br>-19.8% | +6<br>-18% | **+0.6** (buff)<br>**-1.8%** (more recoil reduction) |
| **Rotor 43 5.56x45 sound suppressor** | Ergonomics<br>Recoil | -8<br>-8% | -14<br>-6% | **+6** (less ergo penalty)<br>**-2%** (more recoil reduction) |
| **Yankee Hill Annihilator multi-caliber flash hider** | Ergonomics<br>Recoil | 0 (none)<br>-8% | -0.5<br>-7% | **+0.5** (penalty removed)<br>**-1%** (more recoil reduction) |
| **SA58/FAL 7.62x51 MMW polymer 20-round magazine** | Ergonomics<br>Load/Unload Speed<br>Check Speed | -1<br>-55%<br>-60% | -2<br>-5%<br>-10% | **+1** (less ergo penalty)<br>**-50%** (faster)<br>**-50%** (faster) |
| **PM 9x18PM 84-round makeshift drum magazine** | Ergonomics<br>Load/Unload Speed<br>Check Speed | -5<br>-40%<br>-35% | -10<br>+10%<br>+15% | **+5** (less ergo penalty)<br>**-50%** (faster)<br>**-50%** (faster) |
| **MPX 9x19 F5 MFG 50-round drum magazine** | Ergonomics<br>Load/Unload Speed<br>Check Speed | -5<br>-40%<br>-40% | -10<br>+10%<br>+10% | **+5** (less ergo penalty)<br>**-50%** (faster)<br>**-50%** (faster) |
| **M700 7.62x51 AI AICS 10-round magazine** | Ergonomics<br>Load/Unload Speed<br>Check Speed | -1<br>-50%<br>-50% | -2<br>Removed (0%)<br>Removed (0%) | **+1** (less ergo penalty)<br>**-50%** (faster)<br>**-50%** (faster) |
| **Zenit RK-0 tactical foregrip** | Ergonomics<br>Recoil | +11<br>-4% | +4<br>-1% | **+7** (buff)<br>**-3%** (more recoil reduction) |

## Summary of Mod Effects

* **Ergonomics & Recoil:** Every part provides a **positive** benefit when modded—improving ergonomics by `+0.5` to `+7` and increasing recoil reduction by `-1%` to `-3%` compared to the unmodded baseline.
* **Magazine Handling:** Every magazine receives a **-50%** shift on both Load/Unload Speed and Check Speed when modded—making loading, unloading, and checking mags **50% faster** (turning `+10%` / `+15%` time penalties into `-40%` / `-35%` speed bonuses, or boosting existing negative bonuses).
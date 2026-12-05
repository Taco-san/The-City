# Creating Factions in The-City

Factions in The-City are built on top of SS14's native `department`, `job`, `npcFaction`, `radioChannel`, `accessLevel`, and `statusIcon` systems, tied together by `CityFactionPrototype` and `CityFactionSpecial`.

Once the C# framework in `Content.Shared/_City/Factions/`, `Content.Server/_City/Factions/`, and `Content.Client/_City/Factions/` is in place, **adding a new faction requires zero C# code**—only YAML prototypes and `.ftl` localization.

---

## Standard Faction Folder Layout

For a faction named `<Name>` (example below: **Liu** for Liu Association):

```text
Resources/
├── Prototypes/_City/
│   ├── Factions/<Name>/
│   │   ├── faction.yml      # CityFaction, Department, NpcFaction, Access, Radio, Icons, PlayTimeTracker
│   │   ├── jobs.yml         # Job(s) + CityFactionSpecial, StartingGear, Job SpawnPoints
│   │   ├── gear.yml         # ID Card, PDA, Encryption Key, Headset, Uniform/Coat
│   │   └── mobs.yml         # Admin-spawnable / NPC MobHuman entities
│   └── Weapons/<Name>/
│       └── <name>_weapons.yml  # Faction ClashWeapons & ClashStances
├── Locale/en-US/_City/
│   └── factions/
│       └── <name>.ftl       # Localized strings (prefixed with city-)
└── Textures/_City/          # (Optional) Custom .rsi sprites when replacing placeholders
```

---

## Step-by-Step: Adding a New Faction (Example: Liu Association)

### 1. Copy the Zwei Association Folder as a Template
1. Copy `Resources/Prototypes/_City/Factions/Zwei/` to `Resources/Prototypes/_City/Factions/Liu/`.
2. Copy `Resources/Locale/en-US/_City/factions/zwei.ftl` to `Resources/Locale/en-US/_City/factions/liu.ftl`.
3. Create `Resources/Prototypes/_City/Weapons/Liu/liu_weapons.yml`.

> [!NOTE]
> Follow [`GEMINI.md`](../../../../GEMINI.md): prefix all prototype IDs with `City` (e.g. `CityFactionLiu`, `CityLiuFixer`) and all localization keys with `city-` (e.g. `city-faction-liu-name`).

---

### 2. Claim a Unique Radio Keycode & Frequency
Every `radioChannel` needs a **unique single-character `keycode`** and **`frequency`** across both vanilla and `_City`.

#### Already Claimed Vanilla Keycodes (`Resources/Prototypes/radio_channels.yml`)
`;` (Common), `y` (CentCom), `c` (Command), `e` (Engineering), `m` (Medical), `n` (Science), `s` (Security), `v` (Service), `u` (Supply), `t` (Syndicate), `b` (Binary), `f` (Freelance), `x` (Xenoborg), `z` (Mothership).

#### `_City` Faction Radio Registry (210.x Band)
| Faction | Channel ID | Keycode | Frequency |
| :--- | :--- | :--- | :--- |
| Zwei Association | `CityZwei` | `'w'` | `210.1` |
| *(Example) Liu Association* | `CityLiu` | `'l'` | `210.2` |

Set `longRange: true` on faction radio channels if you want them to work on small test maps without a telecomms server.

---

### 3. Configure `faction.yml`
Update all IDs, colors, and LocIds in `Resources/Prototypes/_City/Factions/Liu/faction.yml`:

- **`cityFaction`** (`CityFactionLiu`):
  - `department`: links to `CityLiu`
  - `npcFaction`: links to `CityLiu` (automatically replaces default `NanoTrasen` on spawn and serves as the single source of truth for friendly/hostile relations)
  - `radioChannel`: links to `CityLiu`
  - `statusIcon`: links to `CityFactionIconLiu`
  - `publicIcon`:
    - `true` for open Fixer Associations / Corps (everyone sees the badge from worn `CityFactionBadge` items).
    - `false` for secretive Syndicates (only fellow faction members and ghosts see the true membership icon).
- **`department`** (`CityLiu`):
  - Add every playable job ID from `jobs.yml` under `roles:`.
  - Higher `weight` sorts the department higher in the Character Setup job list (`CityZwei` uses `50`).
- **`npcFaction`** (`CityLiu`):
  - Single source of truth for diplomacy: list allied faction IDs under `friendly:` and hostile faction IDs under `hostile:`.
- **`accessLevel` & `accessGroup`** (`CityLiu`)
- **`radioChannel`** (`CityLiu`)
- **`statusIcon`** (`CityFactionIconLiu`), **`jobIcon`** (`CityJobIconLiuFixer`), and **`playTimeTracker`** (`CityJobLiuFixer`)

---

### 4. Configure `jobs.yml` & `gear.yml`
In `jobs.yml`, every playable job attaches itself to the faction via `CityFactionSpecial`:

```yaml
- type: job
  id: CityLiuFixer
  name: city-job-name-liu-fixer
  description: city-job-description-liu-fixer
  playTimeTracker: CityJobLiuFixer
  startingGear: CityLiuFixerGear
  icon: "CityJobIconLiuFixer"
  supervisors: city-job-supervisors-liu
  access:
  - CityLiu
  - Maintenance
  special:
  - !type:CityFactionSpecial
    faction: CityFactionLiu
    rank: city-liu-rank-fixer
```

In `gear.yml`, define:
1. `CityLiuIDCard` (`parent: IDCardStandard`, `PresetIdCard: { job: CityLiuFixer }`, plus `CityFactionBadge` with `priority: 10` and `rank: city-liu-rank-fixer`)
2. `CityLiuFixerPDA` (`parent: BasePDA`, `Pda: { id: CityLiuIDCard }`)
3. `CityEncryptionKeyLiu` (`channels: [ CityLiu ]`, `defaultChannel: CityLiu`)
4. `CityClothingHeadsetLiu` (`key_slots: [ CityEncryptionKeyLiu, EncryptionKeyCommon ]`)
5. Uniform/coat/gear entity overrides (`CityClothingUniformLiuFixer`, `CityClothingOuterLiuCoat` with `CityFactionBadge` `priority: 0`)

In `mobs.yml`, define:
1. An admin-spawnable mob (`CityMobLiuFixer`) with `Loadout` + `CityFactionMember` so you can immediately spawn NPCs/test dummies via the spawn menu.

> [!TIP]
> **Badge Model (`CityFactionBadge`)**: Public HUD icons and examine affiliation lines for characters with an inventory are driven by the highest-priority `CityFactionBadge` worn outside pockets (e.g. an ID card inside an equipped PDA slot, or a faction coat/pin). Unequipping or pocketing the badge hides public affiliation and lets characters go undercover or wear another faction's badge, while `CityFactionMember` still tracks true faction membership and `NpcFaction` AI alignment.

---

### 5. Add Localization (`Resources/Locale/en-US/_City/factions/<name>.ftl`)
Provide translations for every LocId referenced in `faction.yml`, `jobs.yml`, and your weapons:
- `city-faction-<name>-name` & `city-faction-<name>-description`
- `city-department-<name>` & `city-department-<name>-description`
- `city-job-name-<role>`, `city-job-description-<role>`, `city-job-supervisors-<name>`
- `city-<name>-rank-<role>`
- `city-access-<name>` & `city-radio-<name>`
- Weapon stance LocIds (e.g. `city-stance-liu-...`)

---

### 6. Enable the Job on `Dev` (or Your `_City` Map)
Add the new job ID(s) under `availableJobs:` in `Resources/Prototypes/Maps/debug.yml` (under `Dev`, inside `# City-Start` / `# City-End`) and place its `CitySpawnPoint*` entity in `Resources/Maps/Test/dev_map.yml`:

```yaml
        - type: StationJobs
          availableJobs:
            CityZweiFixer: [ -1, -1 ]
            CityLiuFixer: [ -1, -1 ]
```

---

### 7. Swapping Placeholder Sprites for Custom `.rsi` Art
All Zwei prototypes inherit vanilla sprites cleanly so nothing blocks testing:
- **Status / Job Icons**: place a 32x32 `.rsi` in `Resources/Textures/_City/Interface/Factions/<name>.rsi` and update `sprite:` + `state:` in `faction.yml` and `City<Name>IDCard` in `gear.yml`.
- **Uniforms / Coats / Weapons**: place `.rsi` files in `Resources/Textures/_City/Clothing/...` or `Resources/Textures/_City/Weapons/...`, then add `Sprite` / `Clothing` `sprite:` overrides in `gear.yml` or `<name>_weapons.yml` (paths are relative to `/Textures/`, e.g. `_City/Clothing/Uniforms/zwei_fixer.rsi`).

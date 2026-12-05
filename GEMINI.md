# The-City - Architecture & Coding Rules

Soft fork of Space Station 14 (`space-wizards/space-station-14`). Custom work is isolated under `_City` (modeled on ColonialMarines14 `_RMC14`) to minimize upstream merge conflicts.

## 1. Folder & Namespace Isolation
- C#: ALL new files go in `Content.Shared/_City/`, `Content.Server/_City/`, `Content.Client/_City/`. Mirror vanilla subfolders (e.g. `Content.Shared/_City/Combat/`).
- Namespaces: `Content.Shared._City.*`, `Content.Server._City.*`, `Content.Client._City.*`.
- YAML prototypes: `Resources/Prototypes/_City/`.
- Localization: `Resources/Locale/en-US/_City/` (`.ftl`).
- Sprites (`.rsi`): `Resources/Textures/_City/`. Maps: `Resources/Maps/_City/`.
- Empty folders keep a `.gitkeep`.

## 2. Vanilla File Rules
- NEVER delete, rename or move upstream vanilla files.
- NEVER edit `RobustToolbox/` or `.gitmodules`.
- Prefer `partial` classes in `_City/` using the vanilla namespace, with `#pragma warning disable IDE0130` at the top of the file. (The vanilla class must already be declared `partial`; adding that keyword is itself an unavoidable edit, so mark it.)
- Prefer new components/systems/event subscriptions over modifying vanilla code; prefer YAML prototype overrides/parenting in `_City/` over editing vanilla YAML.
- Unavoidable edits in vanilla files must be minimal and wrapped:
  ```csharp
  // City-Start
  // your code here
  // City-End
  ```
  In YAML use `# City-Start` / `# City-End`. For one-line changes, keep the original line commented out inside the markers.

## 3. Workflow
- PRs use the `:cl:` changelog format (`.github/PULL_REQUEST_TEMPLATE.md`).
- Do not run `dotnet build` or mass-reformat files unless asked.
- Prefix new prototype IDs / Loc keys with `City` / `city-` to avoid clashes with upstream.
- Always check for duplicated `SubscribeLocalEvent` subscriptions (including across partial class files, inherited `Shared` / `Server` / `Client` systems, and existing upstream systems, as only ONE system may subscribe to any `(Component, Event)` pair) to avoid `EntityEventBus` duplicate subscription errors.

## 4. Species & Content Scope
- Only humans (`Human`) should be taken into account; no other species exist until further stated.
- All upstream non-human species are disabled via partial prototype overrides in `Resources/Prototypes/_City/Partials/species.yml` (the `Resources/Prototypes/_City/Partials/` directory is registered as a partial prototype directory for overriding upstream prototypes without editing vanilla YAML).
# ==============================================================================
# 1. Engine Submodule & Build Outputs (Biggest token/quota savers)
# ==============================================================================
RobustToolbox/
**/bin/
**/obj/
release/
BuildChecker/bin/
BuildChecker/obj/
.vs/
.idea/

# ==============================================================================
# 2. Binary & Non-Text Assets (AI cannot read these, but indexing paths wastes tokens)
# ==============================================================================
Resources/Textures/
Resources/Audio/
Resources/Fonts/
Resources/Shaders/
**/*.png
**/*.ogg
**/*.wav
**/*.ttf
**/*.otf
**/*.rsi/

# ==============================================================================
# 3. Massive Vanilla SS14 Content Folders (Uncomment/keep if not editing vanilla)
# ==============================================================================
# Tip: Antigravity can still read specific vanilla files if you explicitly @-mention
# them in a prompt, even if their parent folder is ignored here.
Resources/Maps/
Resources/Changelog/
Resources/Locale/
!Resources/Locale/en-US/
!Resources/Locale/en-US/_City/

# ==============================================================================
# 4. Non-Gameplay & Packaging Projects
# ==============================================================================
Content.Benchmarks/
Content.Docfx/
Content.IntegrationTests/
Content.MapRenderer/
Content.Packaging/
Content.PatreonParser/
Content.Replay/
Tools/
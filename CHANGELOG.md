# Changelog

## 0.9.5-beta.8 — 2027-01-02

- Allow selected lighting curves during static layer baking and UV island moves.

## 0.9.5-beta.7 — 2027-01-02

- Reduce repeated animation reference scans and writes during SDK completion.

## 0.9.5-beta.6 — 2027-01-02

- Skip redundant asset refreshes and reload incomplete copy batches.

## 0.9.5-beta.5 — 2027-01-02

- Use up to six repeat layouts on eligible main maps and nine on independent secondary layers.

## 0.9.5-beta.4 — 2027-01-02

- Swap smaller UV island regions together with their masks.

## 0.9.5-beta.3 — 2027-01-02

- Support Poiyomi Toon 10.0.33 and selected lighting curves in texture rotation.

## 0.9.5-beta.2 — 2027-01-02

- Bake shared layers in groups and reuse identical composites.

## 0.9.5-beta.1 — 2027-01-02

- Bake eligible second and third lilToon color layers together in shader order.

## 0.9.4 — 2027-01-02

- Optionally cap net texture growth and rotate shared textures together. Keep desktop texture experiments off on Android and iOS.
- Review public delivery details before upload, verify metadata at SDK completion and look up local reports by full fingerprint.
- Diagnose five types of compatibility issues on temporary copies and cancel between builds. See [testing and limits](TESTING.md#094).

## 0.9.4-beta.6 — 2027-01-02

- Rotate shared textures together when the combined result fits the net growth limit.
- Cancel diagnosis between builds while keeping progress and source checks.

## 0.9.4-beta.5 — 2027-01-02

- Use temporary builds to narrow down five types of compatibility issues in the comparison window.

## 0.9.4-beta.4 — 2027-01-02

- Review public fields, stale avatar IDs and changes to the previewed SDK display name before delivery.

## 0.9.4-beta.3 — 2027-01-02

- Check metadata at SDK completion, find local builds by full fingerprint and remove individual history records.

## 0.9.4-beta.2 — 2027-01-02

- Respect the target platform when copying textures and skip desktop texture experiments on Android and iOS.

## 0.9.4-beta.1 — 2027-01-02

- Optionally limit net texture growth across layer baking, island moves and rotation.

## 0.9.3 — 2027-01-02

- Extend synchronized and proportional BlendShape merging, remove cancelling groups when clip timing is preserved and optionally bake constant animation values.
- Add opt-in rigid and skinned accessory merging, bone table compaction, Animator graph reordering and deeper processing for explicitly selected accessory shapes.
- Preserve index-driven shapes and protect MMD paths. New experiments default off. See [testing and limits](TESTING.md#093).

## 0.9.3-beta.10 — 2027-01-02

- Preserve index-driven shape tables, keep structure experiments off for older presets and show Animator reorder counts.

## 0.9.3-beta.9 — 2027-01-01

- Allow deeper processing for explicitly confirmed accessory shapes while retaining MMD path protection.

## 0.9.3-beta.8 — 2027-01-01

- Optionally rearrange Animator states and sub-state machines while preserving entry states, layer order and transition priority. Show accessory and palette counts even when shape processing is off.

## 0.9.3-beta.7 — 2027-01-01

- Optionally compact skin bone tables before shuffling or independently of it.

## 0.9.3-beta.6 — 2027-01-01

- Optionally merge compatible skinned accessories, including parts with different bone orders.

## 0.9.3-beta.5 — 2027-01-01

- Optionally combine compatible rigid accessories sharing one opaque built-in Unlit material.

## 0.9.3-beta.4 — 2027-01-01

- Optionally bake animated shapes whose eligible curves always match their initial weight.

## 0.9.3-beta.3 — 2027-01-01

- Remove fully cancelled synchronized shapes when another curve preserves the entire clip.

## 0.9.3-beta.2 — 2027-01-01

- Support fixed integer ratios from 2:1 to 100:1 when merging proportional single-frame shapes.

## 0.9.3-beta.1 — 2027-01-01

- Merge eligible synchronized BlendShapes across different intermediate frame weights while retaining their breakpoints.

## 0.9.2 — 2027-01-01

- Reuse hierarchy, animation and shader analysis during a build. Recheck the last nonzero frame and vertex first on large BlendShapes.
- Reduce temporary allocations for mesh and bone reordering, UV island analysis and BC7 validation. Rotate large DXT1, DXT5, BC4 and BC5 mips with up to four workers.
- Skip redundant imports and batch saves of generated assets during SDK completion. In one five-pair avatar comparison, the median reduction was 11.7% for tracked ABO stages and 2.1% for the local build. See [the measurements and limits](TESTING.md#performance-against-091).

## 0.9.2-beta.10 — 2027-01-01

- Reduce repeated mesh and animation scans, accelerate texture rotation and batch saves of generated assets during SDK completion. Actual timings depend on the avatar and import settings.

## 0.9.2-beta.9 — 2027-01-01

- Rotate complete DXT1, DXT5, BC4 and BC5 blocks in larger units and use up to four workers for large mips.

## 0.9.2-beta.8 — 2027-01-01

- Reduce temporary vertex, skinning and bone palette arrays while preserving the first bone slot.

## 0.9.2-beta.7 — 2027-01-01

- Avoid empty import batches during SDK completion and limit redundant work on saved subassets and unchanged materials.

## 0.9.2-beta.6 — 2027-01-01

- Read UV island indices directly and reuse identical color calculations when baking large static layers in Linear space.

## 0.9.2-beta.5 — 2027-01-01

- Use smaller buffers for BC7 validation and skip the extra texture upload for known quality rejections.

## 0.9.2-beta.4 — 2027-01-01

- Share shader package and property lookups across materials while checking current texture bindings and overrides separately.

## 0.9.2-beta.3 — 2027-01-01

- Read shared animation clips, object curves and reference poses once during analysis while resolving each Animator root separately.

## 0.9.2-beta.2 — 2027-01-01

- Recheck the last known nonzero frame and vertex first on large BlendShapes and scan empty ranges in pairs.

## 0.9.2-beta.1 — 2027-01-01

- Reuse hierarchy scans during avatar analysis and avoid redundant animation lookups on built-in mesh components.

## 0.9.1 — 2027-01-01

- Combine rotation and half-tile shifts on eligible lilToon main and secondary color maps. Support more local UV island layouts and static layers with a 2× size difference on both axes.
- Rotate eligible emission maps and masks independently on lilToon 2.4.1 and unlocked Poiyomi Toon 10.0.27.
- Keep outline sampling aligned and preserve vertex order for ID masks and randomized fur. Protect materials swapped into a different slot and skip shaders without an asset path.

## 0.9.1-beta.5 — 2026-12-31

- Extend optional half-tile shifts to independent lilToon second and third color maps. Keep one result for shared inputs and fall back to rotation alone when their transforms conflict.
- Skip shaders without an asset path during texture processing instead of passing an empty path to the Unity package manager.

## 0.9.1-beta.4 — 2026-12-31

- Rotate eligible static emission maps and masks independently on lilToon 2.4.1 and unlocked Poiyomi Toon 10.0.27. Reuse compatible shared outputs and respect the sampler used by each slot.
- Preserve material sampling when animation can introduce another renderer or slot with its own overrides.

## 0.9.1-beta.3 — 2026-12-31

- Try the center half and outer quarters for local UV island shifts when neither original half split is safe. Keep the same seam clearance, block alignment and coarse mip checks.

## 0.9.1-beta.2 — 2026-12-31

- Bake eligible lilToon static layers at the larger resolution when both dimensions differ by a factor of two. Check the top-level sampling grid, corresponding lower mips, compressed results and texture budget before replacing either slot.

## 0.9.1-beta.1 — 2026-12-31

- Combine rotation with seeded half-tile shifts on eligible repeating lilToon main maps and masks when both UV experiments are enabled. Shared sampling groups agree on one result.
- Keep outline width and direction maps aligned, preserve very slow scrolling, and protect UV0-based ID masks and UDIM discard.
- Retain vertex order for recognized ID masks and randomized fur, including animated inputs, material overrides and shared meshes.

## 0.9.0 — 2026-12-30

- Preview saved presets and five built-in profiles before applying them. Personal settings and local references stay in place.
- Add an opt-in delivery watermark with the creator and the SDK account's public display name for upload builds. Local tests skip it.
- Expand optional texture processing with renderer and material selection, static lilToon layers, UV island shifts and a shared memory budget.
- Extend fixed BlendShape baking and synchronized shape merging. Keep the first bone index fixed during palette shuffling.
- Reuse animation paths and selected analysis results. Add a bounded project cache and more detailed material comparisons.

## 0.9.0-beta.11 — 2026-12-30

- Keep bone index 0 fixed when reordering skinning bones. Skip unnecessary mesh copies for palettes with fewer than three entries.

## 0.9.0-beta.10 — 2026-12-28

- Preview saved presets and five built-in profiles before applying. Warn when protection is reduced or MMD compatibility is at risk.
- Reuse the original path index and build renamed binding strings only on demand, including for late SDK rewrites.
- Verify repeated Windows builds against the same source. Isolate VPM Pages uploads across workflow retries.

## 0.9.0-beta.9 — 2026-12-28

- Share the same rotated texture across compatible shaders and mesh UV transforms. With asset renaming off, stage streaming inputs only when required after eligibility and budget checks.
- Add a shared texture budget of 1–256 MiB, including built-in Unlit, static layers and UV island shifts. Skip individual groups that exceed the remaining allowance.
- Verify texture assignments, scale, offset and UV0 together. Restore a group on write failure, preserve packed vertex streams and protect meshes referenced by swaps.

## 0.9.0-beta.8 — 2026-12-28

- Bake eligible fixed BlendShapes between authored frames and merge synchronized shapes that share the same frame weights.
- Add an opt-in experiment for standard single-frame shapes driven at exact 2:1 or 4:1 ratios. The comparison preview follows the surviving curve. The report counts baked and merged shapes by type.

## 0.9.0-beta.7 — 2026-12-28

- Add opt-in UV island shifts for eligible lilToon 2.4.1 and built-in Unlit materials on Windows D3D11. Move connected triangles and texture data together without enlarging the atlas or recompressing BC blocks.
- Distinguish local swaps from whole-texture wraps in the report. Apply texture selection and exclusions before either operation.

## 0.9.0-beta.6 — 2026-12-28

- Limit experimental texture processing to selected renderers or materials. Shared users and exclusions are checked before processing.
- Optionally bake one compatible, same-resolution lilToon 2.4.1 color layer on Windows D3D11. Check each mip and report remaining layer references.

## 0.9.0-beta.5 — 2026-12-27

- Speed up empty BlendShape checks on large meshes. Recheck previous nonzero vertices against the current frame on repeat builds.
- Skip repeated BC7 recompression for identical inputs that previously exceeded the quality limit.
- Add a bounded local build cache, enabled by default. Disable or clear it per project in the Inspector.

## 0.9.0-beta.4 — 2026-12-23

- Add an optional public creator and SDK display name watermark for confirmed avatar upload builds. It defaults off and skips Play and local tests.
- Read delivery labels from a built hierarchy and copied materials. Flag incomplete and conflicting records.

## 0.9.0-beta.3 — 2026-12-22

- Reuse animation bindings and renderer lookups during a build. Materials that share a copied shader can start with that shader directly.
- Avoid repeated BC7 recompression when the same texture already failed the 1/255 quality check during experimental rotation.

## 0.9.0-beta.2 — 2026-12-22

- Rotate eligible lilToon second and third layers and Poiyomi alpha and detail maps independently of the main texture.
- Keep coupled masks together and reuse rotated textures across sampling groups. Experimental rotation remains off by default.

## 0.9.0-beta.1 — 2026-12-22

- Locate missing material slots and texture references, including masks, in build comparisons. Compare the remaining slots even when a slot is removed.
- Select an individual renderer, including hidden clothing, and compare previews with an adjustable RGB heatmap. Preview markers are excluded from the measurement.

## 0.8.9 — 2026-12-22

- Fix menu and Animator parameter links when asset renaming is off, protect parameters named with the `blendShape.` prefix, and handle accessories that share a Humanoid bone name.
- Allow selected accessory BlendShapes to be renamed in Aggressive mode. Extend optional merging to groups of identically driven shapes. MMD obfuscation remains off by default.
- Compare Humanoid bindings and poses, replay sampled shapes and locate differences on temporary build copies.
- Show name coverage, retention reasons, BlendShape dependencies and per-stage texture memory estimates in local reports. Compare two local `.vrca` file sizes.
- Reduce repeated scans and stream BlendShape frames during vertex reordering. Support verified copies of readable DXT1 and DXT5 Crunch textures on Unity 6.0 Windows x64 with Direct3D 11.

## 0.8.9-beta.10 — 2026-12-21

- Compare estimated texture memory across build stages. Inspect shared references, copies, UV rotations and textures added late in the build.
- Compare the sizes of two local .vrca files selected in the report window.

## 0.8.9-beta.9 — 2026-12-20

- Add a searchable BlendShape dependency view to local build reports. Inspect input names, paths, clip roots, SDK references and the action taken for each shape.
- Separate observed references from MMD name hints, manual rules and ambiguous bindings. Existing obfuscation defaults are unchanged.
- Resolve a Unity Inspector method name collision and update deprecated calls in the Editor test helpers.

## 0.8.9-beta.8 — 2026-12-20

- Allow exact accessory BlendShape names kept by the character-range rule to be selected for renaming in Aggressive mode. The list starts empty.
- Distinguish character-based MMD precautions in the build report and show how many selected accessory shapes were renamed.

## 0.8.9-beta.7 — 2026-12-20

- Filter comparison results by category and locate matching renderers or Humanoid bones on the temporary copies.
- Switch poses and replay sampled BlendShapes without rebuilding. Show the largest position or normal difference in both previews.
- Record structured issues in the local diagnostics JSON alongside the existing text messages.

## 0.8.9-beta.6 — 2026-12-19

- Compare Humanoid bindings, scale and skinning references in the test window. Optionally sample torso, arm and leg poses, with separate results for each group.
- Distinguish insufficient samples from differences and count inactive SDK muscle mask placeholders separately.
- Reuse two mesh buffers during comparisons and clear stale previews when the selected avatar changes.

## 0.8.9-beta.5 — 2026-12-19

- Fix Humanoid rebuilds blocked by accessories sharing a bone name. Resolve single-root rigs against the original Animator and check all bone bindings after rebinding.
- Show the rule that retained a hierarchy path, including skinning, Humanoid fallback, ambiguous names, reserved paths and serialized references.

## 0.8.9-beta.4 — 2026-12-19

- Rename verified independent copies of readable DXT1 and DXT5 Crunch textures saved by NDMF during Windows x64 builds on Unity 6.0 with Direct3D 11. Retain the original reference if verification fails.
- Report verified Crunch copies and let users hide unmatched resources named exactly `(Clone)` without changing coverage totals.

## 0.8.9-beta.3 — 2026-12-19

- Reduce serialized property traversal while preserving animation and material references. Handle cycles in managed references.
- Measure output name coverage for objects, BlendShape slots and resources. Filter unmatched names and source references.
- Report SDK-stage time spent rechecking copied resources, refreshing metadata and saving generated assets.

## 0.8.9-beta.2 — 2026-12-18

- Fix accidental removal or remapping of Animator parameters whose names begin with `blendShape.`.
- Merge groups of identically driven single-frame shapes with the existing opt-in setting. Sample the entire group during comparison and report reductions separately from empty shapes.
- Index animation bindings once per build, skip zero-weight baking and retain unchanged base vertex streams.

## 0.8.9-beta.1 — 2026-12-18

- Keep local menu controls and Animator parameters linked when asset renaming is off.
- Limit the username in material notices to the public name prefix. Preserve unsaved source assets during build comparisons.
- Stream BlendShape frames during vertex reordering and isolate meshes with additional vertex streams.
- Check nested Animator bindings, sample synchronized shape pairs and verify rotated compressed textures at every mip.
- Filter retained names by reason and keep separate reports for builds with the same fingerprint.

## 0.8.8 — 2026-11-30

- Promote the tested 0.8.8-beta.1 fix for missing Animator audio references in Unity 6.0 Windows builds.
- Carry forward synced parameter name preservation, fewer redundant build scans, and stage timings in build reports.

## 0.8.8-beta.1 — 2026-11-23

- Preserve Animator audio references in Unity 6.0 Windows builds that mix imported audio and textures by using one native copy route per build.

## 0.8.7 — 2026-11-23 (Release withdrawn)

- Preserve network-synced parameter names and their PhysBone families in both modes. Keep readable source and names for Thry/Poiyomi shaders that are still unlocked at SDK completion.
- Reduce repeated hierarchy lookups, resource scans and eligible Unity 6.0 Windows texture imports. Show stage timings and texture copy counts in build reports.

## 0.8.7-beta.3 — 2026-11-23

- Reuse eligible DXT1, DXT5 and BC7 texture import results on Unity 6.0 Windows x64 NDMF builds under Direct3D 11. Preserve the compressed format, mip chain, streaming and sampling settings, and use the file importer for other cases.
- Show native and file-imported texture copy counts in the local build report.

## 0.8.7-beta.2 — 2026-11-22

- Reuse renderer path lookups for animation bindings and share one reference graph across the initial source audit and import preparation.
- Batch audit source identifiers and show ranked processing times in the report.

## 0.8.7-beta.1 — 2026-11-21

- Preserve network-synced parameters and their PhysBone families in both modes to keep names consistent across platform builds.
- Keep the original source and name of Thry/Poiyomi shaders that are still unlocked at SDK completion.

## 0.8.6 — 2026-11-07

- Fix Thry/Poiyomi locking for generated shaders that need readable source and relative includes.
- Reuse compiled shader data, shader lock caches and encoded Windows audio to reduce repeated compilation and imports during builds.
- Reduce repeated resource-reference scans while keeping late SDK resources covered. This release ships the processing code tested in 0.8.6-beta.4.

## 0.8.6-beta.4 — 2026-11-06

- Reuse resource-reference snapshots within unchanged audit/import phases, reducing repeated dependency scans. Recollect references after rewriting and on each later SDK completion or public preparation call.
- Add eight regressions covering late resources, repeated preparation/completion, audit consistency, cyclic/shared menu references and source texture/importer isolation in both modes.

## 0.8.6-beta.3 — 2026-11-06

- On Windows Standalone 64-bit NDMF builds, reuse independent native copies of already-encoded AudioClips instead of reimporting files solely for obfuscated names. Retain encoded resource ranges, compression, loading flags, shared references and late SDK persistence; fall back to file imports if the native contract differs.
- Keep texture imports, other build targets and direct/manual processor calls on their existing routes. Record native audio-copy counts and add eight regressions across both modes and all three audio load types.

## 0.8.6-beta.2 — 2026-11-06

- Reuse native compiled Shader data when naming ordinary and already-locked shaders, avoiding source recompilation solely for a new name. Preserve the readable-source fallback and existing identity exceptions.
- Keep unlocked Thry/Poiyomi source identities stable until locking, then name the final independent compiled copy. Repeated randomized builds can reuse the locker's content cache without changing source materials or shaders.
- Record per-stage Editor timings in local build reports and add cache-reuse, skipped-locking and rendered-pixel regressions. SDK compression and network upload are measured separately; no processing options are disabled for this optimization.

## 0.8.6-beta.1 — 2026-11-05

- Keep Thry/Poiyomi optimizer shaders in independent readable build-source files, rather than binary NDMF containers. Retain generated shader names and source-relative include resolution without changing source materials or shaders.
- Use compact generated disk filenames to avoid repeating the full shader name in the locker's cache paths. Cover both processing modes, late SDK shader references and real Poiyomi locking with native integration checks.

## 0.8.5 — 2026-10-31

- Promote late menu-icon and Animator resource completion from 0.8.5-beta.1. Processing code and asset GUIDs are unchanged from the tested beta.
- Simplify the three-language READMEs, center introductions, clarify mode effects and naming format, and fold detailed installation and build-check guidance.

## 0.8.5-beta.1 — 2026-10-29

- Complete naming and references for imported menu icons and Animator graphs introduced after the main NDMF pass, including builds with audit reports disabled. Preserve icon storage/streaming, menu labels, shared references, late protocol parameters and nested Animator bindings.
- Reuse existing build copies without repeating geometry or hierarchy transforms; persist late native resources independently and save each dirty generated file once. Exclude owned copies from source-reference audit classification.
- Center titles and language links in the three repository READMEs.

## 0.8.4 — 2026-10-28

- Add the centered ABO wordmark to the component Inspector and three-language repository READMEs.
- Use consistent Inspector controls, group related options and rename the VCL manager in guides and update messages.
- Promote the tested beta.1 interface update after the avatar creator's basic online smoke test. Product code and asset GUIDs are unchanged from beta.1.

## 0.8.4-beta.1 — 2026-10-28

- Add the ABO wordmark to the component Inspector header.
- Center Inspector branding, use consistent controls and group related options, including both MMD switches.
- Update package-manager names to VCL in the installation guides, Inspector and repository page.

## 0.8.3 — 2026-10-28

- Promote the generated-material texture-reference fix after the avatar creator confirmed that the originally affected outfit looked correct with beta.1. Processing code and asset GUIDs are unchanged from 0.8.3-beta.1.
- Update public validation guidance with the original-project visual feedback and its scope.

## 0.8.3-beta.1 — 2026-10-28

- Fix generated texture references becoming null on saved material copies. This can remove reflection or MatCap masks, or a main texture, when upstream tools supply unsaved textures that must retain their identity.
- Remap material textures through native APIs by property name, retaining shared bindings, empty slots and texture transforms while preserving material rendering state. Generic serialized-reference rewriting remains in place for other supported asset graphs.
- Add eight saved-material regressions across both modes, readable/unreadable generated masks and resource naming on/off. The pre-fix processor fails six cases; the fix passes all eight without changing the source inputs.

## 0.8.2 — 2026-10-27

- Promote selective Aggressive shape naming, validated original-Avatar fallback and sibling shuffling around fixed indices. Processing logic and asset GUIDs are unchanged from 0.8.2-beta.3.
- Keep the independent MMD object-name option off by default. Client testing found missing expressions with it enabled and recovery after disabling only that option; keep both MMD opt-in options off when MMD expressions are needed.
- Add VRCLL installation/update guidance and package-manager download links, with one download-link group per page. Synchronize the package README, Inspector messages and public validation scope.
- Include the existing test-installation overwrite protections and three-language usage clarifications from the beta series.

## 0.8.2-beta.3 — 2026-10-26

- Shuffle unprotected siblings around fixed MMD and manually preserved path indices, instead of retaining the entire sibling group. UI, duplicate-name groups and existing rig checks keep their protection.
- Add the independent, default-off **Rename MMD objects** option. Allow names such as `Body` to change while retaining compatible shape names, frame data, weights and indices. Validate non-bone MMD nodes separately when keeping the original Avatar; retry the stricter policy if that probe fails. Fixed-path MMD worlds may be affected.
- Add pinned-slot, manual-subtree, MMD object-name, SDK-reference, original-Avatar and preset regressions; update the three-language Inspector and usage guides.

## 0.8.2-beta.2 — 2026-10-26

- In Aggressive mode, rename nonmatching shape names on MMD-compatible meshes while retaining recognized MMD names, every frame and index, and renderer paths. Conservative keeps the full table. Report retained and renamed names separately; nonstandard world name dependencies still need client testing.
- When rebuilding a single root Humanoid fails, validate an original-Avatar rebind with fixed rig paths before continuing to rename unrelated objects. Keep the whole hierarchy for unsupported nested Avatars or a failed fallback probe.
- Add shape-table, viseme/eyelid and Humanoid fallback regressions and document the compatibility limits.

## 0.8.2-beta.1 — 2026-10-26

- Refuse to overwrite existing Assets test installations, folder metadata or linked project directories when using the development sync helper; add installation safety regressions.
- Clarify independent Git update channels, visible username/Avatar ID prefixes and whole-mesh MMD preservation in all three languages and editor tooltips. Use 「積極」 for the Japanese Aggressive mode label.
- Remove direct links to detailed historical test logs from the current validation guide. Avatar processing rules and asset GUIDs are unchanged from 0.8.1.

## 0.8.1 — 2026-10-26

- Promote the MMD expression compatibility change after the avatar owner reported working expressions in a VRChat MMD world with MMD expression obfuscation disabled. Processing code and asset GUIDs are unchanged from beta.1.
- Reorganize public validation guidance around current results, reproducible checks and remaining limits; detailed earlier records remain in Git history.

## 0.8.1-beta.1 — 2026-10-26

- Preserve the complete BlendShape name/data/index table and GameObject path of detected MMD expression renderers in both modes by default, so external world animations can target them.
- Add an explicit **Obfuscate MMD expressions** option for avatars that do not require MMD-world compatibility. Other renderers continue using the selected obfuscation mode.

## 0.8.0 — 2026-10-25

- Promote the beta.3 implementation after the user's online basic-function smoke test; processing code, shaders and asset GUIDs are unchanged from beta.3.
- Include per-subtree Conservative/Aggressive modes, ALCOM/VCC distribution and GUID-checked legacy package migration.
- Include narrowly reviewed NonToon texture rotation and block-based vertex permutation with lower measured build-size overhead on the local test avatar.

## 0.8.0-beta.3 — 2026-10-25

- Reorder vertices in shuffled 128-vertex blocks to retain more mesh compression locality while still changing vertex indices; keep all vertex channels, skin weights, triangles and dynamic BlendShape frames linked.

## 0.8.0-beta.2 — 2026-10-24

- Add experimental UV/texture rotation for the reviewed NonToon 0.3.0 generated shader, limited to a default single-texture material on an independent mesh. Other variants and material settings retain their original sampling.
- Validate uncompressed and DXT5 rendered output and keep the 256 MiB texture budget, format and source-isolation guards.

## 0.8.0-beta.1 — 2026-10-24

- Add Conservative/Aggressive overrides per avatar subtree, with inherited scope resolution and conservative fallback for ambiguous upstream merges and shared resources.
- Publish an ALCOM/VCC community repository index from verified release ZIPs; support GUID-checked migration of legacy unitypackage installations.
- Detect VPM-managed installs so the component directs updates to ALCOM/VCC instead of applying its Git or unitypackage updater.

## 0.7.0 — 2026-10-24

- Promote the tested 0.7.0-beta.2 product to stable after the user's online basic-function smoke test. Processing code, shader contracts and asset GUIDs are unchanged from beta.2.
- Include opt-in texture rotation for reviewed lilToon, unlocked Poiyomi and UnlitWF configurations, with compressed-format preservation, BC7 quality-based retention and corrected Mip Streaming/priority. NonToon conversion remains pending.
- Include shorter ABO release/report titles and the avatar download-size notices. Experimental transforms retain their documented compatibility limits.

## 0.7.0-beta.2 — 2026-10-23

- Fix Mip Streaming and priority on newly rotated textures in both experimental routes; source textures and importers remain untouched.
- Preserve compressed storage with lossless DXT1/DXT5/BC4/BC5 block rotation. BC7 uses the original format with a strict per-mip quality check or retains the entire original material. Reject output-format expansion and incompatible block layouts.
- Shorten release/report/comparison titles to ABO and document possible avatar download-size changes in all README languages.

## 0.7.0-beta.1 — 2026-10-22 (Release withdrawn)

- Extend opt-in texture rotation to reviewed stock lilToon 2.4.1 variants, unlocked Poiyomi Toon 10.0.27 main textures, and UnlitWF 2.14.0 opaque second/back-face layers; NonToon remains explicitly preserved pending rendering validation.
- Add build-only per-mip GPU decoding for supported unreadable/compressed LDR textures, shared-copy reuse, material-atomic preservation and a 256 MiB payload budget; report converted materials/textures and decoding size.
- Compensate material sampling without changing mesh UVs; retain known incompatible features and coordinate/texture animation, while allowing verified color curves, material-slot swaps and unrelated stock-lilToon uniforms. Source assets and importers remain unchanged.

## 0.6.0 — 2026-10-22

- Promote the tested 0.6.0 beta features to stable: build randomization, audits, notices/fingerprints, shape pruning, diagnostics, bone-palette reordering and operation presets.
- Retain opt-in UV/texture rotation and synchronized-shape merging within their existing compatibility limits.
- Clarify in all README languages that notices do not guarantee AI will refuse to assist in reverse-engineering the model. Processing code is unchanged from 0.6.0-beta.3.

## 0.6.0-beta.3 — 2026-10-21

- Add a searchable build-report window, local notice/fingerprint inspection and temporary baseline-versus-obfuscated build checks.
- Reorder copied skin bone palettes with weight/bind-pose remapping; add per-renderer preservation and identity-free operation presets.
- Extend experimental lossless UV rotation to built-in Unlit/Transparent and Unlit/Transparent Cutout. Unsupported shader/data contracts remain preserved.

## 0.6.0-beta.2 — 2026-10-21

- Group readable hierarchy notices, holder and fingerprint under one independently generated container; retain complete material tags.
- Preserve original object transforms and metadata opt-outs; no source-scene changes or runtime components are required.

## 0.6.0-beta.1 — 2026-10-21

- Add per-build randomization, local residual audits with a late SDK check, and exact zero-delta shape/curve pruning.
- Embed optional Chinese/English/Japanese authorization declarations and removable build fingerprints without claiming identity verification or guaranteed AI refusal.
- Add opt-in lossless UV/texture rotation and synchronized dynamic-shape merging within a restricted compatibility matrix; both default off.

## 0.5.1 — 2026-10-20

- Clarify the Hierarchy → Inspector → Add Component entry point in all README languages and the bundled guide.
- Keep release notes as short changelog entries. No obfuscation behavior changes.

## 0.5.0 — 2026-10-20

- License this release under GPL-3.0-only, with matching root/package license text, package metadata and source identifiers. Earlier MIT-licensed releases keep their original terms.
- Shorten Chinese, English, Japanese and bundled READMEs to installation/use guides; keep implementation and compatibility details in ARCHITECTURE.md.
- Update release validation for the GPL identifier and matching license text. Processing, Inspector and updater behavior remain unchanged from 0.4.0.

## 0.4.0 — 2026-10-20

- Use the four Unicode symbols Ì/Í/Î/Ï (U+00CC–00CF) for generated suffixes: 64 symbols carry the existing 128 bits of naming information. Retain visible user prefixes and source component fields/GUIDs.
- Derive shuffle seeds directly from the username-derived byte stream, independently of visible glyphs; update name recognition and safe temporary-path budgets for the new alphabet.
- Default newly added components to the avatar's PipelineManager blueprint ID when available. Keep manual values editable; normal Inspector edits never refill a cleared field.
- Update Chinese/English/Japanese text and add symbol/seed vectors, invalid-name checks, avatar-ID defaults and Unicode audio-path regressions. This remains build-copy obfuscation with no runtime decryption.

## 0.3.2 — 2026-10-20

- Fix Play/SDK preprocessing failures when a long username makes copied audio paths exceed the native importer's Windows path limit.
- Budget temporary texture/audio file paths, compact their disk names when necessary, and retain the full username plus 128 I/l characters on the built objects.
- Preserve the source reference with an explicit report if the output directory leaves insufficient room for a safe copy; keep source files/importers unchanged.
- Add long-path audio sample/byte integrity and overlong-directory fallback regressions.

## 0.3.1 — 2026-10-20

- Refresh legacy package metadata after manual imports that do not trigger assembly reload.
- Recheck the current version before importing a downloaded archive, preventing a stale pending download from downgrading a newer manual installation.
- Add a real-Editor cache-invalidation regression and reload-safe opt-in update-route observer.


## 0.3.0 — 2026-10-20

- Stable release of the verified Git/asset-package updater and reproducible CI distribution.
- Keep automatic installation opt-in, preserve existing component GUIDs/settings and remove temporary installer downloads.


## 0.3.0-rc.1 — 2026-10-20

- Add Chinese/English/Japanese update controls with project-local preferences; default automatic checks on, automatic installation off. Respect original main/beta channels and manual pins.
- Select exact commits from successful push CI, compare SemVer correctly, avoid busy Editor/build states and repeated failed automatic attempts.
- Support Git and official Assets .unitypackage installations. Verify release archive SHA-256 and delete temporary downloads on completion, failure or cancellation, with reload cleanup.
- Add hosted C# update-policy checks and package validation/reproducible archives. Publish immutable-version release assets only after successful trusted pushes.
- Keep Unity/NDMF/Play/input acceptance distinct from hosted package CI.

## 0.3.0-beta.3 — 2026-10-20

- Replace the standard Inspector username input with a native UI Toolkit TextField bound to the existing serialized property, keeping the label-left/input-right layout. Other options and the legacy OnInspectorGUI path retain their existing interface. Size labels against actual Inspector geometry and reserve input width in narrow views.
- Prevent translated caption ChangeEvents from entering the username binding and restoring stale text; synchronize external property changes without emitting input events.
- Rename the Add Component entry and Inspector heading to Avatar Build Obfuscator; retain component class, assembly, fields and script GUID compatibility.
- Add an opt-in preview-scene input fixture with two bound Inspectors, cross-frame keyboard input, Unicode paste, language changes, Undo/Redo and Inspector recreation.

## 0.3.0-beta.2 — 2026-10-20

- Fix Play/SDK preprocessing: permit NDMF's actual default __Generated tree in addition to Assets output, keeping vendor-package and traversal rejection.
- Add a per-component Simplified Chinese / English / Japanese Inspector selector, including option labels, help and tooltips. Display language does not change build configuration.
- Expand to 52 synthetic checks; cover unreadable/Crunch copies in NDMF's default package path and unsafe-output rejection.
- Add opt-in Play-mode observation across domain reload, checking actual SDK callbacks, obfuscated output and return to Edit Mode.

## 0.3.0-beta.1 — 2026-10-20

- Restore visible per-user Unicode prefixes and 128-character ASCII I/l suffixes.
- Expand both modes to hierarchy/path, supported Humanoid, custom parameter and Animator internal-name remapping.
- Add independent BlendShape index and GameObject sibling permutations, plus coherent vertex-stream permutation without runtime decryption.
- Copy imported textures/audio in one batch, including unreadable/Crunch textures, without changing original importers.
- Support readable shader-source copies while preserving recognized fixed contracts such as NadeVision.
- Preserve canonical SDK proxy identities and synced/override graph references.
- Add cancellation boundaries, phase timing, order-independent build/pose validation and batch-import regression coverage.
- Require NDMF1.14.8+ for the APIs used by this version; retain existing component GUID/type/field migration.
- Keep main stable; beta uses the same Git install URL and Package Manager Update.

## 0.2.0 — 2026-10-19

- Rename the repository, component menu, package ID, assemblies and install folder to neutral product names.
- Derive opaque resource names from each user's manually entered username; remove literal username prefixes and author-specific defaults.
- Preserve existing entered values and component references with serialization/type migration and stable .meta GUIDs.
- Add username-dependent sequence, Unicode, uniqueness and empty-input validation.

## 0.1.0 — 2026-10-19

- Add one editor-only Avatar root component, processed automatically by NDMF.
- Legacy naming used literal Unicode prefixes; replaced by username-derived opaque names in 0.2.0.
- Conservative and Aggressive modes, manual shape preservation and renderer exclusions.
- Bake supported fixed/unused shapes; retain and correctly rebind animated shapes, SDK visemes and eyelids.
- Deep-copy animation graphs, synced overrides and override controllers before rewriting.
- Preserve unsupported/unreadable/Crunch resources and uncertain shape integrations.
- Provide Unity package, standard package-directory ZIP, MIT source and opt-in Editor validation tools.

<p align="center">
  <img src="Packages/dev.avatar-tools.build-obfuscator/Editor/Icons/ABOWordmark.png" alt="ABO" width="200">
</p>

<h1 align="center">Avatar Build Obfuscator (ABO)</h1>

<p align="center">
  <a href="README.md">中文</a> · <a href="README.ja.md">日本語</a>
</p>

<p align="center">Build-time obfuscation for VRChat avatars, preserving source assets without a runtime decoder.</p>

## Features

- Rename resources, objects, bones, local parameters, Animator internals and dynamic BlendShapes using your username followed by a random suffix made from Ì, Í, Î and Ï. Network-synced parameters keep their names.
- Bake and remove supported fixed/unused BlendShapes and zero-delta shapes, while retaining required dynamic shapes.
- Shuffle BlendShapes, sibling GameObjects, mesh vertices and skinning bones independently. ABO updates references and keeps the first bone at index 0.
- Randomize each build and write local processing reports; optionally embed multilingual authorization notices and build fingerprints.
- Optionally embed creator and uploader names and check for conflicting marks in the hierarchy and materials.

## Install

The minimum requirements are **Unity 2022.3, Avatar SDK 3.7.0+ and NDMF 1.14.8+**. Install the SDK and [NDMF](https://github.com/bdunderscore/ndmf) in your package manager first.

Windows avatar builds have also been verified on **Unity 6.0**.

**[ALCOM](https://vrc-get.anatawa12.com/zh-hans/alcom/) / [VCC](https://vrchat.com/home/download) / [VCL](https://start.gamemode1.com/pages/vrclearnlauncher/) (recommended)**

1. Open the [package repository page](https://akanecoo.github.io/AvatarBuildObfuscator/) and add the repository using its button, or paste the listed repository URL into your manager.
2. Select your project in the manager and install **Avatar Build Obfuscator** from its package list. Enable prereleases for beta versions.
3. Return to Unity and add the component as described under [Use](#use).

The repository page also links the official NDMF repository. **Choose one installation method to avoid duplicate copies.**

<details>
<summary>Git, unitypackage and migration</summary>

**Git:** Open **Window → Package Manager → ＋ → Add package from git URL…** and enter:

```text
https://github.com/AKaNecoo/AvatarBuildObfuscator.git?path=/Packages/dev.avatar-tools.build-obfuscator#main
```

Use `#beta` for test releases.

**unitypackage:** Download and import a `.unitypackage` from [Releases](https://github.com/AKaNecoo/AvatarBuildObfuscator/releases).

**Moving to VPM:** First remove a Git installation in Package Manager, then install through ALCOM, VCC or VCL. VPM can migrate legacy `.unitypackage` folders by GUID. Keep your own model assets outside the plugin folder; retain the component settings on your avatar.

</details>

## Use

1. Select the avatar root in **Hierarchy**. At the bottom of **Inspector**, click **Add Component**, search for **Avatar Build Obfuscator** and add it.
2. Confirm or enter your username and choose a mode.
3. Build normally with the VRChat SDK. Inspect the build copy; original Hierarchy and Project names stay unchanged.

| Mode | Behavior |
| --- | --- |
| Conservative (default) | Prioritizes compatibility and preserves dependencies it cannot verify. |
| Aggressive | Expands obfuscation coverage and accepts unknown compatibility risks; test functionality and external integrations before use. |

**What to expect:** Conservative mode prioritizes compatibility, so its changes may be less noticeable. Aggressive mode covers more and usually produces more noticeable obfuscation, with higher compatibility risks.

**For MMD expressions, keep both Obfuscate MMD expressions and Rename MMD objects off.** Object renaming changes hierarchy paths and can break MMD expressions.

**Quick settings and presets** shows changes before you apply them. **Quick test** skips some protection and reporting during iteration. Switch to **Everyday** or restore your own preset before uploading.

<details>
<summary>More settings and build checks</summary>

- **MMD compatibility** disables both MMD options and deep accessory processing. **Selected textures** requires a limited selection. **Client delivery** keeps experimental options and leaves watermark consent to you. Built-in profiles keep the current mode, personal information, disclosure settings, budget and object selections.
- The component supports Simplified Chinese, English and Japanese. Switch operations independently or use preservation lists to skip selected Renderer operations.
- **Subtree mode overrides** let body, clothing and accessories use separate modes. Presets store only operation switches and mode. See the [implementation guide](ARCHITECTURE.md) for shared-resource and other detailed rules.
- **Show latest build report** shows name coverage and stage timings. Filter objects, BlendShapes and resources without a matching rename, or check notices and fingerprints.
- Open **BlendShape dependencies** in the report to search by input name, path or clip. Check SDK references, MMD name hints and processing results. External bindings can go undetected. Review the local report in the project Library before sharing it.
- Open **Bundle size and texture memory** to check texture copies, shared references and UV rotations by stage. The estimate uses the Texture2D format and all mip levels. Select two local `.vrca` files built for the same avatar, platform and compression settings to compare file sizes.
- **Test build and comparison** checks bindings, skinning and BlendShapes on temporary copies. Switch between the initial, torso, arm and leg views. Filter issues by category and select one to inspect matching parts. An orange ring marks the largest position or normal difference. Close the window to clear the copies. Test in VRChat as well.
- **Diagnose** in the comparison window checks gestures or outfits, MMD, facial expressions or lip sync, materials or UVs, and skinning. Up to four builds disable related settings on trial copies only. Use the results to narrow the search and retest in VRChat. Cancel in the progress window to stop after the current build and clear the copies.
- Material issues identify the affected slot and texture property. Select a renderer to inspect hidden clothing. The heatmap shows per-pixel RGB differences from yellow to red and ignores differences up to 3/255 by default. Animated shaders can also cause differences. Use the heatmap for visual review.
- **Rename accessory shapes** is experimental and requires Aggressive mode. Leave both MMD options off, add the accessory’s Skinned Mesh Renderer and select names kept because of their characters, such as Japanese kana or kanji. Avoid names used by external controls. Manual preservation takes priority.
- **Rename accessory shapes** offers deeper processing in Aggressive mode. Confirm all names held by the character rule on that accessory before enabling baking, merging or reordering. Exclude accessories with external animation.
- **Bake static layers** (experimental, off by default) bakes one or both eligible lilToon 2.4.1 color layers into the base in order. Requires Windows D3D11, normal blending and equal sizes or a supported 2× difference. An independently scrolling third layer can stay live above a baked second layer. Materials sharing textures are checked together. The report separates baked layer slots from distinct textures no longer referenced. Selected brightness curves on stock lilToon now allow static baking and UV island moves. Layer, color, mask and UV animation still block those operations.
- **UV island shifts** and **UV / texture rotation** are experimental and off by default. On Windows D3D11, ABO first tries moving mesh UVs and textures together on supported lilToon 2.4.1 and built-in Unlit materials. For local shifts, ABO tries each half first, then the center half or an outer quarter. With both options enabled, eligible repeating lilToon main, second and third color maps can rotate with a half-tile shift along U, V or both. Groups sharing a texture must agree on the shift. See the build report for counts. If a full band cannot move, two patches each one quarter of the texture width and height can swap while the rest stays in place.
- With both options on, eligible repeating main maps can use up to six layouts and independent second or third layers up to nine. Linked masks restrict the available transforms. Uniform or symmetric textures may look identical.
- Texture rotation allows selected lighting curves on lilToon 2.4.1, Poiyomi Toon 10.0.27 and 10.0.33, and UnlitWF 2.14.0. Locked Poiyomi materials and animations that change sampling remain protected.
- **Texture budget** is shared by the three texture experiments (1–256 MiB, default 256). Materials can reuse a rotation of the same input. Groups that exceed the remaining budget are skipped. The budget includes intermediate textures and all mip levels. Check download size and GPU memory separately.
- Texture experiments require a Windows x64 target, the Windows editor with D3D11, and the built-in render pipeline. Android and iOS retain unsupported textures while other obfuscation can still run.
- **Limit net texture growth** defaults off. Choose 0–256 MiB (initial value 32). At zero, texture experiments may not increase the estimated total of referenced textures. Originals still in use count toward the total. Materials sharing a texture can rotate together when their combined change fits. This does not cap download size.
- **Limit texture processing** covers layer baking, UV island shifts and rotation. List a material or all renderers using it. Empty lists select nothing.
- **Local build cache** is on by default. On repeat builds, ABO rechecks known nonzero vertices on large meshes and skips BC7 recompression when the same input previously failed the quality check. Disable or clear the cache for this project in the component.
- SDK completion checks current references. It skips a second scan of verified animation objects and revisits them after relevant changes.
- After batch import, ABO skips an extra refresh in Unity 6 when all copies are available. Unity 2022.3 refreshes once before loading the files. The report breaks down import time by stage.
- **Performance update** Reduce repeated mesh and animation scans, accelerate texture rotation and batch saves of generated assets during SDK completion. Actual timings depend on the avatar and import settings.
- Experimental **UV/texture rotation** and **synchronized-shape merging** default off. Eligible lilToon second and third layers, Poiyomi alpha masks and detail maps can rotate independently. Both shaders also support selected static emission maps and masks, even when the main texture stays unchanged. See the [compatibility matrix](ARCHITECTURE.md#exact-pruning-and-experimental-transforms) for supported configurations.
- Eligible fixed multi-frame shapes can be baked. Synchronized shapes can have different intermediate frames if all end at 100 with matching initial weights and known curves. Optionally enable **Include proportional shapes** for standard single-frame shapes that maintain a fixed integer ratio from 2:1 to 100:1. Add externally driven shapes to the preserve list. Enable empty-shape cleanup with synchronized merging to remove groups that cancel exactly without shortening any clip.
- Both modes preserve the shape table when animation addresses weights by index. New structure experiments default off.
- **Reorder Animator graphs** changes state and sub-state machine layouts on copies and preserves transition priority. Test gestures and outfits.
- **Compact skin bone tables** removes unreferenced slots while keeping slot zero and every bone in the hierarchy.
- **Merge rigid accessories** joins eligible sibling parts with identical transforms, bounds and a shared opaque built-in Unlit material. The objects stay in the hierarchy. **Merge skinned accessories** additionally requires matching bones and bind poses. Parts with BlendShapes stay separate.
- **Bake constant animated shapes** can fold an adjustment into the mesh when every known curve stays at the default value. Preserve any externally driven shapes.

</details>

## Notes

- **Delivery watermark** is off by default. Enter the creator or reuse the rights holder, then check the SDK display name. A confirmed upload build makes both names public. Uploading for someone else records your account. Play and local tests skip the watermark. Use **Inspect a built avatar** on a build copy or imported model. Marks can be changed or removed and cannot prove identity or responsibility for a leak.
- Open **Delivery watermark and preflight** to review the public prefix, notice and MMD risks. With delivery enabled, verify the SDK name before uploading. The preview flags changed display names but cannot distinguish accounts with identical names.
- Search local build reports with the full 32-character lowercase hexadecimal fingerprint. The SDK completion check flags missing or conflicting notices, fingerprints and delivery labels. Deleting one history entry leaves the latest snapshot intact.
- **Public prefix** — Up to 32 characters of your username appear in generated names and embedded material notices. New components default to the existing avatar ID. Enter a username if there is no ID or you prefer to keep it private.
- **Download size** — Obfuscation may increase the avatar's download size, and experimental texture rotation may increase it further. Check the SDK build statistics before uploading.
- **Protection limits** — Obfuscation does not guarantee protection against extraction. Texture pixels, final geometry and required dynamic BlendShapes remain extractable.
- **Authorization notice** — The holder, contact information and additional terms you enter are public. The notice cannot verify identity or guarantee that AI will refuse to assist with reverse engineering the model.

## Update

- **VPM:** Update in ALCOM, VCC or VCL.
- **Git / unitypackage:** Use the component's version/update panel; Git also supports Package Manager.
- Automatic checks default on; automatic installation defaults off. Package-based updates remove temporary downloads afterward.

<details>
<summary>Switching Git channels</summary>

`#main` and `#beta` update independently and do not switch channels automatically. To move from beta to stable, add the same Git URL ending in `#main` again in Package Manager; existing component settings are retained.

</details>

## Feedback and documentation

Report bugs through [GitHub Issues](https://github.com/AKaNecoo/AvatarBuildObfuscator/issues) or [kiinemaki@qq.com](mailto:kiinemaki@qq.com). Include your ABO/Unity versions, mode, reproduction steps and relevant log excerpts.

[Detailed rules and implementation](ARCHITECTURE.md) · [Validation scope](TESTING.md) · [Changelog](CHANGELOG.md) · [GPL-3.0 license](LICENSE)

From 0.5.0, licensed under GPL-3.0-only. Earlier published versions retain their MIT license; dependencies keep their own terms.

Inspired by name-obfuscation ideas in [cocokoishi/AvatarObfuscator](https://github.com/cocokoishi/AvatarObfuscator), with independently maintained build-copy handling, reference remapping and compatibility rules.

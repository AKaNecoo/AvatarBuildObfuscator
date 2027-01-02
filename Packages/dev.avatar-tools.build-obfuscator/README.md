# Avatar Build Obfuscator (ABO)

[中文](https://github.com/AKaNecoo/AvatarBuildObfuscator/blob/main/README.md) · [English](https://github.com/AKaNecoo/AvatarBuildObfuscator/blob/main/README.en.md) · [日本語](https://github.com/AKaNecoo/AvatarBuildObfuscator/blob/main/README.ja.md)

Package managers / 软件包管理器 / パッケージマネージャー: [ALCOM](https://vrc-get.anatawa12.com/zh-hans/alcom/) · [VCC](https://vrchat.com/home/download) · [VCL](https://start.gamemode1.com/pages/vrclearnlauncher/)

## 中文

VRChat Avatar 构建时混淆工具，自动处理 NDMF 构建副本，不覆盖源资产，无需运行时解密。

可从[软件包仓库页](https://akanecoo.github.io/AvatarBuildObfuscator/)安装并由 ALCOM／VCC／VCL 更新；Git 或 `.unitypackage` 请只选一种安装方式，迁移步骤见仓库说明。

1. 在 **Hierarchy** 选中 Avatar 根对象，在右侧 **Inspector** 底部点击 **Add Component（添加组件）**，搜索并选择 **Avatar Build Obfuscator**。
2. 填写用户名并选择保守或激进模式。新组件默认读取已有 Avatar ID，可自行修改。该值的前缀（最多 32 字符）会出现在混淆名称和材质中的授权声明里，不希望公开时请更换。
3. 使用 VRChat SDK 正常构建；源工程名称保持原样。

报告中的 **形变依赖** 可按 ABO 处理前的名称、路径或动画片段查找形变，查看 SDK 引用、MMD 名称推断和处理结果。外部引用可能无法检测。报告仅存于工程 Library，分享前请检查内容。

打开 **包大小与贴图显存**，可按阶段查看贴图副本、共享引用和 UV 旋转带来的变化。显存按 Texture2D 格式和全部 Mip 估算。手动选择两个同模型、同平台、同压缩设置的 `.vrca` 文件可比较本地包大小。

**快速配置与预设** 会先列出将开启或关闭的选项，点击应用后才写入组件。内置方案保留处理模式、个人资料、公开信息开关、贴图预算和局部选择。需要保留当前的自定义开关时，请先保存预设。

- **快速测试** 跳过资源改名、网格与形变处理、实验功能和报告。上传前请切回**日常使用**或重新应用自己的预设。
- **MMD 兼容** 关闭两项 MMD 混淆和配件形变深度处理。**重点贴图** 需要先在实验功能中限定并选择范围。
- **委托交付** 恢复常规处理和报告，启用每次随机化，保留实验选项。交付水印需要在原创溯源中单独开启。

组件可打开可搜索的构建报告、核对声明与指纹，或生成临时副本做构建对照。对照检查可切换姿势、筛选差异并定位部件，橙圈标出最大位置差或法线差。关闭窗口后清理副本，实际功能仍需在 VRChat 内测试。支持蒙皮骨骼索引表重排（保留第 0 项）、按 Renderer 保留处理项，以及不含身份信息的设置预设。

**按症状排查** 可在对照窗口中检查手势或换装、MMD、表情或口型、材质或 UV、蒙皮问题。最多构建 4 次，只在临时副本上关闭相关选项。结果用于缩小排查范围，仍需在游戏里复测。可在进度窗口取消排查，当前单次构建结束后停止并清理副本。

材质差异会标明槽位和贴图属性。选择渲染器可单独对照隐藏的衣物。热图用黄色到红色表示逐像素 RGB 差异，默认忽略不超过 3/255 的变化。动态 Shader 也可能造成差异，热图仅供目视检查。

支持“用户名＋`Ì/Í/Î/Ï`”名称混淆、固定／未使用 BlendShape 烘焙移除，以及形变、同级对象和顶点顺序重排。保守保护未知依赖，激进允许未知兼容风险。

可按子树选择保守／激进；共享资源及全局参数保守优先，无法确认的合并来源会保留并报告。

可每次构建随机化、裁剪空形变、生成本地审计、嵌入三语授权声明与指纹。声明中的权利人和联系地址会公开；声明不认证身份，也不保证 AI 会拒绝协助逆向本模型。UV/贴图旋转与同步形变合并为默认关闭的实验选项。

**形变处理** 支持烘焙符合条件的固定多帧形态键。末帧权重为 100，初始权重和全部已知曲线一致时，部分中间帧权重不同的形态键也可同步合并。另可勾选“同时合并等比例形变”，处理初始权重与全部已知动画始终保持 2:1 至 100:1 之间固定整数比例的标准单帧形态键。两项合并默认关闭。请手动保留外部驱动的形态键。 同时开启空形变清理与同步合并，还可移除逐帧完全抵消且不影响动画时长的形态键组。

动画按索引控制形态键时，两种模式都会保留对应网格的形态键表。新增结构实验默认关闭。

激进模式下可在**配件形变改名**中开启深度处理。确认配件所有因字符规则保留的名称后，才可对其执行已启用的烘焙、合并或重排。不要选择依赖外部动画的配件。

**重排 Animator 内部结构**可调整构建副本中的状态和子状态机布局，保留过渡优先级。请测试手势和换装。

**精简蒙皮骨骼索引表**可移除未被权重引用的槽位，保留首项和层级中的骨骼。

实验性的**合并同组静态配件**仅处理同级、变换和边界相同、共用内置不透明 Unlit 材质的部分配件。物体层级保留。 **合并同组蒙皮配件**还要求骨骼与绑定矩阵匹配，带形态键的配件会保留。

可单独开启**烘焙恒定动画形变**，把默认值和所有已知动画始终一致的部分调整烘焙到网格。外部驱动需手动保留。

**合成静态图层**（实验，默认关闭）按原顺序将 lilToon 2.4.1 的第二、第三主色图层中的一层或两层合入底图。仅处理 Windows D3D11 下符合条件的普通混合。支持同尺寸和通过画质检查的两倍尺寸差。第三层独立滚动时可只合成第二层。共用贴图的材质会一起检查。报告分别统计已合成的图层槽和不再独立引用的贴图。标准 lilToon 的部分亮度动画可与静态合成和 UV 岛换位共用。改变图层、颜色、遮罩或 UV 的动画仍会阻止相应处理。

**UV 岛换位**和**UV 与贴图旋转**均为实验功能，默认关闭。Windows D3D11 下优先移动兼容的 lilToon 2.4.1 或内置 Unlit 网格 UV 和贴图。局部换位先尝试上下或左右两半，再尝试中间半幅或边缘四分之一。两项同时开启时，符合条件的 lilToon 平铺主贴图及第二、第三层贴图可在旋转时沿水平、垂直或两个方向平移半幅。共享同一贴图的采样组需要兼容。报告会列出实际处理数量。整条区域无法交换时，还可尝试交换两块宽高各占贴图四分之一的小区域，保留其他部分。

同时开启两项实验时，符合条件的平铺主图最多有 6 种布局，独立的第二、第三层最多有 9 种。关联遮罩会限制可用的变换。纯色或对称图的可见变化可能较少。

贴图旋转支持部分带光照动画的 lilToon 2.4.1、Poiyomi Toon 10.0.27 和 10.0.33、UnlitWF 2.14.0 材质。已锁定的 Poiyomi 材质及影响采样的动画仍会保留。

**生成贴图预算** 由三项贴图实验共用，默认 256 MiB，可调至 1–256 MiB。相同输入的旋转结果可跨材质复用。超出预算时只跳过当前组。预算包含中间贴图及各级 Mip，实际下载大小和显存占用请另行检查。

贴图实验仅在 Windows 编辑器使用 D3D11、内置渲染管线并以 Windows x64 为目标时运行。Android 和 iOS 保留不兼容的原图，其他混淆照常处理。

**限制贴图净增量**默认关闭。开启后可设 0–256 MiB，初始值 32 MiB。设为 0 时，仅允许贴图实验后仍被引用的贴图总量估算不增加。原图还有其他引用时仍计入。共用贴图的材质可合并计算，符合上限时一起旋转。此上限不控制下载大小。

**仅保护指定贴图范围** 适用于图层合成、UV 岛换位和旋转。可选材质或 Renderer。共享材质需直接指定，或选中全部使用者。列表为空时跳过处理。

**本地构建缓存**默认开启。重复构建时，ABO 会复查大型网格中已知有变化的顶点，并跳过相同 BC7 贴图已确认会超出画质容差的重压缩。可在组件中按工程关闭或清空缓存。

SDK 收尾会重新检查当前引用。确认无需修复的动画对象可跳过重复扫描，后续变化仍会触发复查。

Unity 6 在批量导入的副本全部就绪时跳过额外刷新。Unity 2022.3 在读取副本前统一刷新一次。报告列出导入各阶段的耗时。
**本版优化**　减少网格和动画的重复分析，优化贴图旋转、临时内存和 SDK 批量保存。实际耗时取决于模型和导入设置。

**原创溯源** 默认关闭。开启「嵌入交付水印」后，填写制作者或沿用权利人，上传前核对 SDK 昵称。确认上传构建后，两项名称会随模型公开，代传会记录你的账号。Play 和本地测试跳过。可用「读取模型中的交付信息」检查构建副本或已导入模型。水印可被修改或删除，无法证明身份或泄露责任。

展开**原创溯源与交付预检**可核对公开前缀、声明和 MMD 风险。启用交付水印后，请在上传前检查 SDK 昵称。预览期间昵称变化会提示，同名账号无法区分。

构建报告可按完整的 32 位小写十六进制指纹查找本机记录。SDK 收尾时会检查声明、指纹和交付信息是否缺失或冲突。确认删除单条历史后，最近一次构建快照仍会保留。

实验旋转支持部分 lilToon 2.4.1、Poiyomi 10.0.27 和 10.0.33、UnlitWF 2.14.0，以及已验证的 NonToon 0.3.0 默认单贴图配置。具体范围见仓库兼容说明。即使主贴图保留，符合条件的 lilToon 第二、第三层贴图和 Poiyomi 透明遮罩、细节贴图仍可独立旋转。两者的部分静态发光贴图和遮罩也支持独立旋转。

混淆可能增加 Avatar 的下载大小，增幅因模型和选项而异；实验性贴图旋转可能进一步增大体积。上传前请查看 SDK 构建统计。

**配件形变改名**（实验）仅在激进模式下生效。保持两个 MMD 开关关闭，在此项中添加配件的 Skinned Mesh Renderer，勾选因日文或汉字等字符被保留的名称。只选择不依赖外部控制的形变，手动保留优先。

需要 MMD 表情时，请保持“允许混淆 MMD 表情”和“允许混淆 MMD 对象名”均关闭。对象改名会改变 Body 等路径，已在实际 MMD 世界中确认可导致表情失效。保守保留兼容网格整表；激进默认保留匹配名称、全部形变数据和索引，同时混淆其余名称。规则含日文／汉字、Blink、a 等；非标准世界的额外名称仍需实测。

Git／安装包可在组件内检查和安装更新；VPM 安装请在 ALCOM／VCC／VCL 中更新。自动安装默认关闭。混淆不保证防提取，贴图、最终几何和必要动态形变仍可提取。

Git 的 `#main`／`#beta` 独立更新。转正式版时，在 Package Manager 用末尾为 `#main` 的同一 URL 重新添加；组件设置保留。

## English

Build-time obfuscation for VRChat avatars. NDMF processes a build copy without overwriting source assets; no runtime decoder is required.

Install from the [package repository page](https://akanecoo.github.io/AvatarBuildObfuscator/) and update through ALCOM/VCC/VCL. Use only one installation route; see the repository guide when migrating from Git or a unitypackage.

1. Select the avatar root in **Hierarchy**. Click **Add Component** at the bottom of **Inspector**, then search for and select **Avatar Build Obfuscator**.
2. Enter your username and choose Conservative or Aggressive. New components default to an existing avatar ID. Up to 32 characters appear in generated names and embedded material notices. Change the value before building if you want to keep it private.
3. Build normally with the VRChat SDK; original project names stay unchanged.

Open **BlendShape dependencies** in the report to search by input name, path or clip. Check SDK references, MMD name hints and processing results. External bindings can go undetected. Review the local report in the project Library before sharing it.

Open **Bundle size and texture memory** to check texture copies, shared references and UV rotations by stage. The estimate uses the Texture2D format and all mip levels. Select two local `.vrca` files built for the same avatar, platform and compression settings to compare file sizes.

**Quick settings and presets** lists changes before you apply them. Built-in profiles keep your mode, personal details, disclosure choices, texture budget and local selections. Save a custom preset first if you want to restore your current switches later.

- **Quick test** skips asset renaming, mesh and shape processing, experiments and reporting. Apply **Everyday** or your saved preset before uploading.
- **MMD compatibility** turns off both MMD options and deep accessory processing. **Selected textures** requires a limited selection under Experiments.
- **Client delivery** restores standard operations and reporting, enables fresh randomization and keeps experimental settings. Enable the delivery watermark separately if needed.

Open searchable build reports, inspect notices/fingerprints, or compare temporary builds from the component. Switch poses and filter issues to inspect matched parts. An orange ring marks the largest position or normal difference. Closing the window removes the copies. Test in VRChat as well. Supports bone palette shuffling with index 0 fixed, per-renderer preservation and identity-free operation presets.

**Diagnose** in the comparison window checks gestures or outfits, MMD, facial expressions or lip sync, materials or UVs, and skinning. Up to four builds disable related settings on trial copies only. Use the results to narrow the search and retest in VRChat. Cancel in the progress window to stop after the current build and clear the copies.

Material issues identify the affected slot and texture property. Select a renderer to inspect hidden clothing. The heatmap shows per-pixel RGB differences from yellow to red and ignores differences up to 3/255 by default. Animated shaders can also cause differences. Use the heatmap for visual review.

Supports username + `Ì/Í/Î/Ï` names, baking/removing supported fixed or unused BlendShapes, and morph/sibling/vertex order shuffling. Conservative protects unknown dependencies; Aggressive accepts unknown compatibility risks.

Choose Conservative or Aggressive per subtree. Shared resources and global parameters use the safer policy; ambiguous merged origins are retained and reported.

Supports per-build randomization, zero-delta pruning, local audits, authorization notices and fingerprints. Declared holders/contacts are public; the notice does not authenticate ownership or guarantee that AI will refuse to assist in reverse-engineering the model. Experimental UV/texture rotation and synchronized-shape merging default off.

**BlendShapes** can be baked at a fixed pose even with multiple frames. Synchronized shapes can have different intermediate frames if all end at 100 with matching initial weights and known curves. Enable **Include proportional shapes** for standard single-frame shapes that maintain a fixed integer ratio from 2:1 to 100:1 at rest and across all known clips. Both merge options default off. Preserve externally driven shapes manually. Enable empty-shape cleanup with synchronized merging to remove groups that cancel exactly without shortening any clip.

Both modes preserve the shape table when animation addresses weights by index. New structure experiments default off.

**Rename accessory shapes** now offers deeper processing in Aggressive mode. Confirm all names held by the character rule on that accessory before enabling baking, merging or reordering. Exclude accessories with external animation.

**Reorder Animator graphs** changes state and sub-state machine layouts on copies and preserves transition priority. Test gestures and outfits.

**Compact skin bone tables** removes unreferenced slots while keeping slot zero and every bone in the hierarchy.

**Merge rigid accessories** joins eligible sibling parts with identical transforms, bounds and a shared opaque built-in Unlit material. The objects stay in the hierarchy. **Merge skinned accessories** additionally requires matching bones and bind poses. Parts with BlendShapes stay separate.

**Bake constant animated shapes** can fold an adjustment into the mesh when every known curve stays at the default value. Preserve any externally driven shapes.

**Bake static layers** (experimental, off by default) bakes one or both eligible lilToon 2.4.1 color layers into the base in order. Requires Windows D3D11, normal blending and equal sizes or a supported 2× difference. An independently scrolling third layer can stay live above a baked second layer. Materials sharing textures are checked together. The report separates baked layer slots from distinct textures no longer referenced. Selected brightness curves on stock lilToon now allow static baking and UV island moves. Layer, color, mask and UV animation still block those operations.

**UV island shifts** and **UV / texture rotation** are experimental and off by default. On Windows D3D11, ABO first tries moving mesh UVs and textures together on supported lilToon 2.4.1 and built-in Unlit materials. For local shifts, ABO tries each half first, then the center half or an outer quarter. With both options enabled, eligible repeating lilToon main, second and third color maps can rotate with a half-tile shift along U, V or both. Groups sharing a texture must agree on the shift. See the build report for counts. If a full band cannot move, two patches each one quarter of the texture width and height can swap while the rest stays in place.

With both options on, eligible repeating main maps can use up to six layouts and independent second or third layers up to nine. Linked masks restrict the available transforms. Uniform or symmetric textures may look identical.

Texture rotation allows selected lighting curves on lilToon 2.4.1, Poiyomi Toon 10.0.27 and 10.0.33, and UnlitWF 2.14.0. Locked Poiyomi materials and animations that change sampling remain protected.

**Texture budget** is shared by the three texture experiments (1–256 MiB, default 256). Materials can reuse a rotation of the same input. Groups that exceed the remaining budget are skipped. The budget includes intermediate textures and all mip levels. Check download size and GPU memory separately.

Texture experiments require a Windows x64 target, the Windows editor with D3D11, and the built-in render pipeline. Android and iOS retain unsupported textures while other obfuscation can still run.

**Limit net texture growth** defaults off. Choose 0–256 MiB (initial value 32). At zero, texture experiments may not increase the estimated total of referenced textures. Originals still in use count toward the total. Materials sharing a texture can rotate together when their combined change fits. This does not cap download size.

**Limit texture processing** covers layer baking, UV island shifts and rotation. List a material or all renderers using it. Empty lists select nothing.

**Local build cache** is on by default. On repeat builds, ABO rechecks known nonzero vertices on large meshes and skips BC7 recompression when the same input previously failed the quality check. Disable or clear the cache for this project in the component.

SDK completion checks current references. It skips a second scan of verified animation objects and revisits them after relevant changes.

After batch import, ABO skips an extra refresh in Unity 6 when all copies are available. Unity 2022.3 refreshes once before loading the files. The report breaks down import time by stage.
**Performance update** Reduce repeated mesh and animation scans, accelerate texture rotation and batch saves of generated assets during SDK completion. Actual timings depend on the avatar and import settings.

**Delivery watermark** is off by default. Enter the creator or reuse the rights holder, then check the SDK display name. A confirmed upload build makes both names public. Uploading for someone else records your account. Play and local tests skip the watermark. Use **Inspect a built avatar** on a build copy or imported model. Marks can be changed or removed and cannot prove identity or responsibility for a leak.

Open **Delivery watermark and preflight** to review the public prefix, notice and MMD risks. With delivery enabled, verify the SDK name before uploading. The preview flags changed display names but cannot distinguish accounts with identical names.

Search local build reports with the full 32-character lowercase hexadecimal fingerprint. The SDK completion check flags missing or conflicting notices, fingerprints and delivery labels. Deleting one history entry leaves the latest snapshot intact.

Experimental rotation covers selected lilToon 2.4.1, Poiyomi 10.0.27 and 10.0.33, and UnlitWF 2.14.0 configurations, plus the reviewed NonToon 0.3.0 default single-texture setup; see the repository compatibility matrix. Eligible lilToon second and third layers, Poiyomi alpha masks and detail maps can rotate independently. Both shaders also support selected static emission maps and masks, even when the main texture stays unchanged.

Obfuscation may increase the avatar's download size; the amount depends on the model and enabled options. Experimental texture rotation may increase it further. Check the SDK build statistics before uploading.

**Rename accessory shapes** is experimental and requires Aggressive mode. Leave both MMD options off, add the accessory’s Skinned Mesh Renderer and select names kept because of their characters, such as Japanese kana or kanji. Avoid names used by external controls. Manual preservation takes priority.

For MMD expressions, keep both **Obfuscate MMD expressions** and **Rename MMD objects** off. Renaming objects changes paths such as Body; client testing confirmed missing expressions in an MMD world. Conservative retains the whole matching shape table. By default, Aggressive keeps matching names, all frame data and indices while renaming other shapes. Rules include Japanese/Chinese characters, Blink and a; nonstandard worlds may require extra names.

Choose the display language in the component. Git/unitypackage installs can check and install updates there; update VPM installs in ALCOM/VCC/VCL. Automatic installation defaults off. Textures, final geometry and required dynamic shapes remain extractable.

Git `#main`/`#beta` update independently. To switch to stable, add the same URL ending in `#main` again in Package Manager; component settings are retained.

## 日本語

VRChat アバターのビルド時難読化ツールです。NDMF がコピーを処理し、元アセットは上書きしません。実行時復号は不要です。

[パッケージリポジトリのページ](https://akanecoo.github.io/AvatarBuildObfuscator/)から導入し、ALCOM／VCC／VCL で更新できます。導入方式は一つだけ使用してください。Git や unitypackage からの移行はリポジトリの説明をご確認ください。

1. **Hierarchy** でルートを選択し、右側の **Inspector** 下部で **Add Component（コンポーネントを追加）** をクリックします。**Avatar Build Obfuscator** を検索して選びます。
2. ユーザー名と保守／積極モードを設定します。新規追加時は既存の Avatar ID が初期値になります。先頭部分（最大32文字）は生成名とマテリアルに埋め込む許諾声明に使われるため、公開したくない場合は変更してください。
3. VRChat SDK で通常どおりビルドします。元の名前は変わりません。

レポートの **ブレンドシェイプの参照** では、ABO 処理前の名前・パス・クリップ名で検索し、SDK 参照、名前による MMD 推定、処理結果を確認できます。外部参照は検出できない場合があります。レポートはプロジェクトの Library にのみ保存されます。共有前に内容をご確認ください。

**バンドルサイズとテクスチャメモリ** で、各段階のテクスチャのコピー、共有参照、UV 回転による変化を確認できます。メモリは Texture2D の形式と全 Mip から推定します。同じアバター・プラットフォーム・圧縮設定でビルドしたローカルの `.vrca` ファイルを 2 つ選ぶと、サイズを比較できます。

**クイック設定とプリセット** では、変更内容を確認してから適用できます。組み込みの設定は、モード、個人情報、公開設定、テクスチャ予算、個別指定を維持します。現在のスイッチ設定に戻したい場合は、先にプリセットを保存してください。

- **簡易テスト** はアセット改名、メッシュ・シェイプ処理、実験機能、レポートを省きます。アップロード前に **通常利用** または保存したプリセットを適用してください。
- **MMD 互換** は MMD の 2 項目とアクセサリーの追加処理をオフにします。**指定テクスチャ** は実験機能で先に対象範囲を限定して選択してください。
- **納品** は標準処理とレポートを復元し、毎回のランダム化を有効にして実験設定を維持します。納品透かしは必要に応じて別途有効にしてください。

コンポーネントからレポート検索・声明と識別子の照合・一時ビルド比較ができます。ポーズを切り替え、差分を絞り込んで対象を確認できます。位置または法線の差が最大の点をオレンジの円で示します。ウィンドウを閉じると一時コピーを削除します。検査は VRChat 内のテストの代わりにはなりません。ボーン表の並べ替え（先頭は固定）・Renderer ごとの保持・名義情報を含まないプリセットに対応します。

比較画面の **原因を切り分ける** では、ジェスチャー・着替え、MMD、表情・リップシンク、マテリアル・UV、スキニングを調べられます。最大 4 回のビルドで試験用コピーの関連設定だけをオフにします。結果を参考に VRChat 内で再確認してください。進捗画面でキャンセルすると、進行中のビルドが終わり次第停止し、コピーを削除します。

マテリアルの差分にはスロットとテクスチャのプロパティが表示されます。レンダラーを選ぶと非表示の衣装も確認できます。差分図では画素ごとの RGB の差を黄から赤で示し、初期設定では 3/255 以下の差を無視します。動的なシェーダーでも差が生じるため、目視確認にお使いください。

「ユーザー名＋`Ì/Í/Î/Ï`」の名前、対応可能な固定・未使用 BlendShape のベイクと除去、形状・兄弟・頂点順の並べ替えに対応します。保守は未知の依存を保護し、積極は未知の互換性リスクを許容します。

サブツリーごとに保守／積極を選べます。共有リソースと全体パラメータは安全側を優先し、統合元を特定できない場合は保持して報告します。

ビルドごとのランダム化・空形状の削除・ローカル監査・許諾声明と識別子に対応します。申告した権利者・連絡先は公開されます。声明は本人確認を行わず、AI が本モデルのリバースエンジニアリングへの協力を拒否することも保証しません。実験的な UV/テクスチャ回転・同期形状統合は既定で無効です。

**BlendShape の処理** では、条件を満たす固定の複数フレーム形状もベイクできます。最終フレームが 100 で、初期ウェイトと既知の全カーブが一致すれば、中間フレームの異なる形状も条件に応じて統合できます。さらに「比例する形状も統合」を有効にすると、初期状態と既知の全クリップで比率が 2:1 から 100:1 までの一定の整数比となる標準の単一フレーム形状も対象になります。統合はどちらも既定で無効です。外部から制御する形状は保持リストに追加してください。 空形状の削除を併用すると、完全に相殺し合う形状も、クリップの長さを保てる場合に削除できます。

ウェイトをインデックスで制御する場合、どちらのモードでも対象の形状一覧を保持します。新しい構造関連の実験機能は既定で無効です。

積極モードでは、文字種で保護されるアクセサリーの対象名をすべて確認した場合に限り、ベイクや統合、並べ替えを追加で許可できます。外部制御の対象は除外してください。

**Animator 内の並べ替え** は、遷移の優先順位を保ちながらコピー上のステートとサブステートマシンの配置を変更します。ジェスチャーと着せ替えをご確認ください。

**スキンのボーン表を整理** は、先頭と階層上のボーンを保持して未参照の項目だけを削除します。

**固定アクセサリーの統合** は、同じ親、変換、境界、不透明な組み込み Unlit マテリアルを共有する一部のパーツに対応します。階層は維持します。 **スキン付きアクセサリーの統合** にはボーンとバインドポーズの一致も必要です。BlendShape のあるパーツは保持します。

**一定値のアニメーション形状をベイク** では、既知の全カーブが常に初期値と一致する調整をメッシュに反映できます。外部入力を使う形状は保持してください。

**静的レイヤーを統合**（実験、既定で無効）は、lilToon 2.4.1 のメインカラー第2層・第3層の片方または両方を順番にベース画像へ統合します。Windows D3D11 の通常合成で、同じ解像度または条件を満たす2倍の解像度差に対応します。第3層だけが独立してスクロールする場合、第2層だけを統合できます。画像を共有するマテリアルはまとめて確認します。統合したスロット数と参照がなくなった画像数を別々に表示します。標準の lilToon では一部の明るさアニメーションと静的統合・UV アイランド移動を併用できます。レイヤー、色、マスク、UV が変化する場合は該当処理を見送ります。

**UV アイランドの移動**と**UV・テクスチャ回転**は実験機能で、初期設定では無効です。Windows D3D11 では、対応する lilToon 2.4.1 と組み込み Unlit のメッシュ UV と画像を先に移動します。局所移動では上下・左右の半分を先に試し、次に中央半分または端の4分の1を試します。両方を有効にすると、条件を満たす lilToon の繰り返し画像（メインカラー、第2・第3レイヤー）を回転時に縦・横または両方向に半タイルずらせます。共有画像では各グループの設定に互換性が必要です。処理件数はビルドレポートで確認できます。帯全体を移動できない場合は、幅と高さがそれぞれ画像の 1/4 の領域を 2 か所だけ入れ替えます。

両方を有効にすると、条件を満たすリピート画像の配置はメインで最大 6 通り、独立した第2・第3層で最大 9 通りです。連動するマスクによって選択肢が制限されます。単色や対称の画像では見た目が変わらない場合があります。

lilToon 2.4.1、Poiyomi Toon 10.0.27・10.0.33、UnlitWF 2.14.0 の一部の明るさアニメーションに対応しました。ロック済みの Poiyomi マテリアルやサンプリングを変えるアニメーションは保持します。

**生成テクスチャ予算** は3つのテクスチャ実験で共有します（1～256 MiB、既定値 256）。同じ入力の回転結果はマテリアル間で再利用します。予算を超えたグループのみスキップします。中間出力と全ミップを含むため、ダウンロードサイズと実際の VRAM 使用量は別途ご確認ください。

テクスチャ実験には Windows x64 向けのビルド、Windows エディターの D3D11 とビルトインレンダーパイプラインが必要です。Android と iOS では未対応のテクスチャを保持し、他の難読化を続けます。

**テクスチャの純増量を制限** は既定で無効です。0～256 MiB（初期値 32）で指定します。0 では処理後も参照されるテクスチャの推定合計が増える変更を見送ります。元画像が使われていれば合計に含めます。テクスチャを共有するマテリアルは、合計が上限内に収まれば一緒に回転できます。ダウンロードサイズの上限ではありません。

**テクスチャ処理の範囲を限定** はレイヤー統合、UV アイランドの移動、回転に適用されます。マテリアルを直接指定するか、それを使うすべての Renderer を選択します。両リストが空の場合は処理しません。

**ローカルビルドキャッシュ**は既定で有効です。再ビルド時は、大きなメッシュで前回変化があった頂点を再確認します。前回の再圧縮で画質の許容範囲を超えた BC7 テクスチャは、入力が同じなら再圧縮を省きます。コンポーネントからプロジェクト単位で無効化・消去できます。

SDK の最終処理で現在の参照を確認します。検証済みのアニメーションは重複走査を省き、関連する変更があれば再確認します。

Unity 6 では一括インポート後に全コピーを取得できれば追加更新を省きます。Unity 2022.3 では読み込み前に一度まとめて更新します。レポートで各工程の所要時間を確認できます。
**今回の最適化**　メッシュとアニメーションの重複解析を減らし、テクスチャ回転と生成アセットの一括保存を高速化しました。効果はアバターとインポート設定によって異なります。

**納品情報** は既定で無効です。制作者名を入力するか権利者名を使用し、SDK の表示名を確認してください。アップロード用ビルドと確認できた場合のみ両方の名前が公開されます。代理投稿では自分のアカウントが記録されます。Play とローカルテストは対象外です。**モデルの納品情報を確認** でビルドコピーや導入済みモデルを確認できます。透かしは改変・削除でき、本人や流出の責任を証明できません。

**納品情報と事前チェック** で公開される接頭辞、宣言、MMD の注意点を確認できます。納品透かしを有効にした場合は、アップロード前に SDK の表示名をご確認ください。同じ表示名のアカウントは区別できません。

32 桁の小文字の 16 進数でビルド履歴を検索できます。SDK 処理の最後に、宣言、識別子、納品情報の欠落や不一致を確認します。履歴を 1 件削除しても最新のスナップショットは残ります。

実験的な回転は lilToon 2.4.1・Poiyomi 10.0.27・10.0.33、UnlitWF 2.14.0 の一部設定と、検証済みの NonToon 0.3.0 標準・単一テクスチャ設定に対応します。詳細はリポジトリの対応表をご確認ください。メインテクスチャを保持する場合も、対象の lilToon 第2・第3レイヤーや Poiyomi のアルファマスクとディテールマップを個別に回転できます。両シェーダーの静的な発光マップとマスクも一部対応しています。

難読化によりアバターのダウンロードサイズが増える場合があります。増加量はモデルや設定によって異なり、実験的なテクスチャ回転でさらに増える場合があります。アップロード前に SDK のビルド統計をご確認ください。

実験機能の **アクセサリーの形状名を変更** は積極モードでのみ有効です。MMD の両項目をオフにしたまま、アクセサリーの Skinned Mesh Renderer を追加し、かな・漢字などの文字種によって保持された名前を選びます。外部から制御する形状は選ばないでください。手動の保持設定が優先されます。

MMD 表情が必要な場合は「MMD 表情を難読化」と「MMD オブジェクト名を変更」を両方オフにしてください。改名すると Body などのパスが変わり、実際の MMD ワールドで表情が動作しなくなることが確認されています。保守は対象メッシュの全形状を保持し、積極は既定で一致する名前と全データ・インデックスを保持しながら他の形状を改名します。日本語・漢字や Blink・a などが対象で、独自ワールドの追加名は実測が必要です。

コンポーネントで言語を選べます。Git／unitypackage の更新はコンポーネントから、VPM の更新は ALCOM／VCC／VCL から行います。自動インストールは初期状態でオフです。テクスチャ、最終形状、必要な動的形状は抽出可能です。

Git の `#main`／`#beta` は個別に更新されます。安定版へ切り替える場合は末尾を `#main` にした同じ URL を Package Manager で再追加します。コンポーネント設定は保持されます。

---

**Unity 2022.3 · Avatar SDK 3.7.0+ · NDMF 1.14.8+** (minimum / 最低要求 / 最低動作環境)

**Unity 6.0** (Windows avatar builds verified / 已验证 Windows Avatar 构建 / Windows 向けアバターのビルドを確認済み)

[Installation and full documentation / 安装与完整说明 / 導入・詳細](https://github.com/AKaNecoo/AvatarBuildObfuscator)

License: [GPL-3.0-only](LICENSE). Copyright (c) 2026 Avatar Build Obfuscator contributors. Earlier MIT releases and separately installed dependencies retain their original terms.

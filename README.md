<p align="center">
  <img src="Packages/dev.avatar-tools.build-obfuscator/Editor/Icons/ABOWordmark.png" alt="ABO" width="200">
</p>

<h1 align="center">Avatar Build Obfuscator (ABO)</h1>

<p align="center">
  <a href="README.en.md">English</a> · <a href="README.ja.md">日本語</a>
</p>

<p align="center">为 VRChat Avatar 提供构建时混淆，保留源资产，无需运行时解密。</p>

## 功能

- 混淆资源、对象、骨骼、本地参数、Animator 内部及动态 BlendShape 名称，格式为“用户名＋随机后缀”，后缀使用 Ì、Í、Î、Ï 四种字符。网络同步参数保留原名。
- 烘焙并移除可处理的固定／未使用 BlendShape，清理无效果空形变，保留必要的动态形变。
- 单独打乱 BlendShape、同级 GameObject、网格顶点和蒙皮骨骼索引表，并更新相关引用。骨骼表始终保留第 0 项。
- 每次构建可重新随机化，生成本地处理报告；可选嵌入三语授权声明和构建指纹。
- 可在上传时嵌入制作者和 SDK 登录昵称，读取模型时检查两者是否与材质记录一致。

## 安装

最低要求为 **Unity 2022.3、Avatar SDK 3.7.0+ 和 NDMF 1.14.8+**。请先在软件包管理器中安装 SDK 和 [NDMF](https://github.com/bdunderscore/ndmf)。

**Unity 6.0** 也已通过 Windows Avatar 构建验证。

**[ALCOM](https://vrc-get.anatawa12.com/zh-hans/alcom/)／[VCC](https://vrchat.com/home/download)／[VCL](https://start.gamemode1.com/pages/vrclearnlauncher/)（推荐）**

1. 打开[软件包仓库页](https://akanecoo.github.io/AvatarBuildObfuscator/)，点击添加仓库；也可在管理器中手动填写页面上的仓库地址。
2. 在管理器中选择工程，到软件包管理中安装 **Avatar Build Obfuscator**。beta 版需开启预发布版本。
3. 回到 Unity，按下方[使用](#使用)步骤给 Avatar 添加组件。

仓库页也提供 NDMF 官方仓库入口。**安装方式只选一种，避免重复安装。**

<details>
<summary>Git、unitypackage 安装与迁移</summary>

**Git：** 打开 **Window → Package Manager → ＋ → Add package from git URL…**，输入：

```text
https://github.com/AKaNecoo/AvatarBuildObfuscator.git?path=/Packages/dev.avatar-tools.build-obfuscator#main
```

测试版将末尾改为 `#beta`。

**unitypackage：** 从 [Releases](https://github.com/AKaNecoo/AvatarBuildObfuscator/releases) 下载并导入 `.unitypackage`。

**转用 VPM：** Git 版先在 Package Manager 中移除本包，再从 ALCOM／VCC／VCL 安装。VPM 可按 GUID 迁移旧 `.unitypackage` 目录。插件目录内不要存放自己的模型资产，场景上的组件设置无需删除。

</details>

## 使用

1. 在 **Hierarchy** 选中 Avatar 根对象，到右侧 **Inspector** 底部点击 **Add Component（添加组件）**，搜索 **Avatar Build Obfuscator** 并添加。
2. 确认或填写用户名，选择处理模式。
3. 使用 VRChat SDK 正常构建。效果在构建副本中查看，源 Hierarchy 和 Project 名称保持原样。

| 模式 | 说明 |
| --- | --- |
| 保守（默认） | 优先保持兼容，保留尚无法确认的依赖。 |
| 激进 | 扩大混淆范围，允许未知兼容风险，使用前需实测功能与外部联动。 |

**效果提示：** 保守模式优先兼容，混淆变化可能不明显；激进模式的混淆范围更广，通常效果更明显，但兼容风险也更高。

**需要 MMD 表情时，请保持“允许混淆 MMD 表情”和“允许混淆 MMD 对象名”均关闭。** 对象改名会改变原有路径，可能导致 MMD 表情失效。

**快速配置与预设** 可先预览改动，再点击应用。频繁调试时可用**快速测试**，它会关闭部分混淆和报告。上传前请切回**日常使用**或恢复自己的预设。

<details>
<summary>更多设置与构建检查</summary>

- **MMD 兼容** 关闭两项 MMD 混淆和配件形变深度处理。**重点贴图** 需要先指定处理范围。**委托交付** 保留当前实验选项，交付水印仍需手动开启。内置方案保留当前模式、个人资料、公开设置、预算和对象选择。
- 组件支持简体中文、English、日本語。处理项可独立开关，也可通过保留列表跳过指定 Renderer 的处理。
- **按子树设置模式** 可为身体、衣服或配件分别选择；预设只保存处理开关与模式。共享资源和其他详细规则见[实现说明](ARCHITECTURE.md)。
- **查看最近一次构建报告** 可查看本次构建的名称混淆覆盖率和耗时，筛选未改名的对象、形态键和资源，核对声明与指纹。
- 报告中的 **形变依赖** 可按 ABO 处理前的名称、路径或动画片段查找形变，查看 SDK 引用、MMD 名称推断和处理结果。外部引用可能无法检测。报告仅存于工程 Library，分享前请检查内容。
- 打开 **包大小与贴图显存**，可按阶段查看贴图副本、共享引用和 UV 旋转带来的变化。显存按 Texture2D 格式和全部 Mip 估算。手动选择两个同模型、同平台、同压缩设置的 `.vrca` 文件可比较本地包大小。
- **测试构建与对照检查** 在临时副本上核对绑定、蒙皮和形变。可切换初始、躯干、双臂和双腿预览。按类别选择差异可定位对应部件，橙圈标出最大位置差或法线差。关闭窗口会清理副本，实际功能仍需在 VRChat 内测试。
- 材质差异会标明槽位和贴图属性。选择渲染器可单独对照隐藏的衣物。热图用黄色到红色表示逐像素 RGB 差异，默认忽略不超过 3/255 的变化。动态 Shader 也可能造成差异，热图仅供目视检查。
- **配件形变改名**（实验）仅在激进模式下生效。保持两个 MMD 开关关闭，在此项中添加配件的 Skinned Mesh Renderer，勾选因日文或汉字等字符被保留的名称。只选择不依赖外部控制的形变，手动保留优先。
- 激进模式下可在**配件形变改名**中开启深度处理。确认配件所有因字符规则保留的名称后，才可对其执行已启用的烘焙、合并或重排。不要选择依赖外部动画的配件。
- **合成静态图层**（实验，默认关闭）可将符合条件的 lilToon 2.4.1 第二或第三主色图层合入底图。仅限 Windows D3D11 的普通混合。支持同分辨率，也可尝试宽高都相差一倍的图层。通过检查后按较大尺寸合成。动画、共享贴图或采样不兼容时保留原图。
- **UV 岛换位**和**UV 与贴图旋转**均为实验功能，默认关闭。Windows D3D11 下优先移动兼容的 lilToon 2.4.1 或内置 Unlit 网格 UV 和贴图。局部换位先尝试上下或左右两半，再尝试中间半幅或边缘四分之一。两项同时开启时，符合条件的 lilToon 平铺主贴图及第二、第三层贴图可在旋转时沿水平、垂直或两个方向平移半幅。共享同一贴图的采样组需要兼容。报告会列出实际处理数量。
- **生成贴图预算** 由三项贴图实验共用，默认 256 MiB，可调至 1–256 MiB。相同输入的旋转结果可跨材质复用。超出预算时只跳过当前组。预算包含中间贴图及各级 Mip，实际下载大小和显存占用请另行检查。
- **仅保护指定贴图范围** 适用于图层合成、UV 岛换位和旋转。可选材质或 Renderer。共享材质需直接指定，或选中全部使用者。列表为空时跳过处理。
- **本地构建缓存**默认开启。重复构建时，ABO 会复查大型网格中已知有变化的顶点，并跳过相同 BC7 贴图已确认会超出画质容差的重压缩。可在组件中按工程关闭或清空缓存。
- **本版优化**　减少网格和动画的重复分析，优化贴图旋转、临时内存和 SDK 批量保存。实际耗时取决于模型和导入设置。
- 实验性的 **UV／贴图旋转** 和 **同步形变合并** 默认关闭。即使主贴图保留，符合条件的 lilToon 第二、第三层贴图和 Poiyomi 透明遮罩、细节贴图仍可独立旋转。两者的部分静态发光贴图和遮罩也支持独立旋转。支持范围见[兼容说明](ARCHITECTURE.md#exact-pruning-and-experimental-transforms)。
- 符合条件的固定多帧形态键可直接烘焙。末帧权重为 100，初始权重和全部已知曲线一致时，部分中间帧权重不同的形态键也可同步合并。另可勾选 **同时合并等比例形变**，处理始终保持 2:1 至 100:1 之间固定整数比例的标准单帧形态键。外部驱动的形态键请加入保留列表。 同时开启空形变清理与同步合并，还可移除逐帧完全抵消且不影响动画时长的形态键组。
- 动画按索引控制形态键时，两种模式都会保留对应网格的形态键表。新增结构实验默认关闭。
- **重排 Animator 内部结构**可调整构建副本中的状态和子状态机布局，保留过渡优先级。请测试手势和换装。
- **精简蒙皮骨骼索引表**可移除未被权重引用的槽位，保留首项和层级中的骨骼。
- 实验性的**合并同组静态配件**仅处理同级、变换和边界相同、共用内置不透明 Unlit 材质的部分配件。物体层级保留。 **合并同组蒙皮配件**还要求骨骼与绑定矩阵匹配，带形态键的配件会保留。
- 可单独开启**烘焙恒定动画形变**，把默认值和所有已知动画始终一致的部分调整烘焙到网格。外部驱动需手动保留。

</details>

## 注意

- **原创溯源** 默认关闭。开启「嵌入交付水印」后，填写制作者或沿用权利人，上传前核对 SDK 昵称。确认上传构建后，两项名称会随模型公开，代传会记录你的账号。Play 和本地测试跳过。可用「读取模型中的交付信息」检查构建副本或已导入模型。水印可被修改或删除，无法证明身份或泄露责任。
- **公开前缀** 最多取用户名的前 32 个字符，用于混淆名称和材质中的授权声明。新组件默认使用已有 Avatar ID。没有 ID 或不想公开这段内容时，请自行填写用户名。
- **下载体积** 可能因混淆而增加，启用实验性贴图旋转时尤其需要留意。上传前请查看 SDK 构建统计。
- **混淆无法阻止提取**。贴图像素、最终几何和必要的动态 BlendShape 仍可获取。
- **授权声明** 会公开填写的权利人、联系方式和补充条款。声明无法证明身份，也不保证 AI 拒绝协助逆向本模型。

## 更新

- **VPM：** 在 ALCOM／VCC／VCL 中更新。
- **Git／unitypackage：** 在组件的**版本与更新**中操作；Git 也可使用 Package Manager。
- 自动检查默认开启，自动安装默认关闭；安装包更新后会删除临时下载文件。

<details>
<summary>Git 渠道切换</summary>

`#main` 和 `#beta` 独立更新，不会自动跨渠道切换。测试版转正式版时，在 Package Manager 用末尾为 `#main` 的同一 Git URL 重新添加，现有组件设置会保留。

</details>

## 反馈与更多

Bug 反馈：[GitHub Issues](https://github.com/AKaNecoo/AvatarBuildObfuscator/issues) · [kiinemaki@qq.com](mailto:kiinemaki@qq.com)。请附上 ABO／Unity 版本、使用模式、复现步骤及相关日志片段。

[详细规则与实现](ARCHITECTURE.md) · [验证范围](TESTING.md) · [更新日志](CHANGELOG.md) · [GPL-3.0 许可证](LICENSE)

自 0.5.0 起采用 GPL-3.0-only；更早已发布版本保留原 MIT 授权。依赖遵循各自许可证。

参考 [cocokoishi/AvatarObfuscator](https://github.com/cocokoishi/AvatarObfuscator) 的名称混淆思路，独立维护构建副本、引用重映射与兼容规则。

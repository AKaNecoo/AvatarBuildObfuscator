## 中文

- 修复关闭资源名混淆时本地菜单参数与 Animator 失联的问题。材质声明只使用用户名的公开前缀。
- 优化含 BlendShape 的网格重排，逐级校验实验性贴图旋转结果。
- 构建报告可按保留原因筛选。对照检查保护未保存资源并检查嵌套 Animator 绑定。

## English

- Keep local menu and Animator parameters linked when asset renaming is off. Limit usernames in material notices to the public prefix.
- Speed up vertex reordering on meshes with BlendShapes and verify each mip during experimental compressed texture rotation.
- Filter reports by preservation reason. Protect unsaved assets and check nested Animator bindings during comparisons.

## 日本語

- アセット名の難読化がオフでもローカルメニューと Animator のパラメーターが連動するよう修正。マテリアルの声明に記載するユーザー名は公開部分のみに変更。
- BlendShape を含むメッシュの頂点並べ替えを高速化。実験的な圧縮テクスチャ回転で各ミップレベルを検証。
- レポートに保持理由の絞り込みを追加。ビルド比較時に未保存のアセットを保護し、子階層の Animator の参照先を検査。

## 中文

- 跨材质复用旋转结果，减少包内重复贴图。关闭资源改名时，按需复制流送贴图。
- 新增生成贴图预算，超限时跳过当前组。改进网格切换与 UV 写入保护。

## English

- Share rotated textures across materials to reduce duplicate payloads. With asset renaming off, copy streaming inputs on demand.
- Set a shared texture budget, skip over-budget groups and protect UVs during mesh swaps and failed writes.

## 日本語

- マテリアル間で回転結果を共有し、配布データ内の重複を削減します。アセット名の変更が無効な場合、必要なストリーミングテクスチャだけをコピーします。
- 生成テクスチャの予算を追加しました。予算を超えたグループをスキップし、メッシュ切り替え時や書き込み失敗時の UV を保護します。

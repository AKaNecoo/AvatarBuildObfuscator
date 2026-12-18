## 中文

- 修复清理空形变时可能误删同名 Animator 参数动画的问题。
- 实验性同步形变合并支持多个形态键合为一个，报告显示合并组数和减少量。
- 减少动画重复扫描，跳过零权重形变的顶点计算。

## English

- Preserve Animator parameter curves that share a name with a BlendShape binding.
- Merge groups of identically driven shapes with the experimental option and report the reduction.
- Reduce repeated animation scans and skip vertex calculations for zero-weight shapes.

## 日本語

- 空の形状を削除する際に、同名の Animator パラメーターのカーブまで削除される問題を修正。
- 実験的な同期形状統合で複数の形状を一つにまとめ、グループ数と削減数を表示。
- アニメーションの重複走査を減らし、ウェイトがゼロの形状の頂点計算を省略。

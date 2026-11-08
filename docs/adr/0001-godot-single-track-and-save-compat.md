# Godot 单线开发与存档兼容口径

仓库同时维护 TS 原版（Phaser 4，`src/`）与 Godot 4.5 C# 移植（`godot/`），共用 `public/content` 与 `public/assets`；2026-11-08 经探索拷问定案：TS 版即日停更、零维护，代码永久保留作对拍测试的行为 oracle（`tests/support/godot-domain.ts` 直接引用它），线上部署 https://catgo.online:4002 冻结不再更新；Godot 版为唯一活跃开发线。跨引擎存档互读与原版（Inotia 4 1.2.9）存档读档均不承诺、不验收、也不加拒绝逻辑（读不了走现有坏档/空槽路径），原包档仅作公式核验的调研工具、不进产品。

## Consequences

- 对拍基线因此冻结稳定，但 TS 侧新发现的问题不再修复；内容校验职责由 C#「内容消费与校验」组承接（TS 的 `validate:content` bug 弃修）。
- 现阶段玩家即开发者本人：若把 TS 存档带进 Godot，读档失败风险自担。
- 将来若要跨引擎互读或原包档兼容，需重新开规格立项，不在收尾范围内。

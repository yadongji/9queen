# 余烬渡口 · Emberwatch

Windows x64 单机卡牌会战游戏。玩家用手牌招募部队、在渡口布防，再派双方军团进入同一片低多边形 3D 战场；八场会战之后守住渡口的火。

日常开发请看 **[WORKFLOW.md](WORKFLOW.md)**（环境、三条命令、版本源、热更链路）。

## 试玩

双击 `Builds/Windows-0.3.0/Emberwatch.exe`。要点：

1. 底部选中手牌，点击战场空位部署。灰槊卫放前排，巡炬手/鸣炉炮放后排。
2. 同名牌打到同类一阶部队上可融合升阶（最高三阶，伤害与生命大幅提升）。
3. 「淬火军令」强化选中部队；「渡口补给」「誓火重燃」补金币与士气。
4. 点「两军出阵」开战。战后三选一，并自动补一张援军牌。
5. 士气归零或决战失利即结束。

## 内容规模（0.3.0）

- **6 个兵种**：灰槊卫（抗线）、巡炬手（远程）、鸣炉炮（溅射）、裂灰矛手（穿刺）、余烬医者（治疗）、誓火吟者（相邻增伤）
- **6 种敌人**：泥沼游卒、烬骥骑手（冲锋）、沼角兽（厚甲）、爆囊蠕者（自爆）、裂体泥胎（分裂）、喷焰巫祝（远程）
- **8 场会战**，逐波引入新敌种，终战为混编军团
- **卡牌稀有度**：常 / 良 / 稀，影响卡面与奖励池

## 配置与热更新

基础配置在 [`Assets/Resources/emberwatch_balance.json`](Assets/Resources/emberwatch_balance.json)。
Lua 补丁示例在 [`Assets/StreamingAssets/Patches/emberwatch_balance.lua`](Assets/StreamingAssets/Patches/emberwatch_balance.lua)。

补丁放在 `%USERPROFILE%\AppData\LocalLow\Emberwatch\Emberwatch\Patches\` 即可覆盖随包版本；
带 `patch_manifest.json` 时会先做 SHA-256 校验，校验失败自动回退。详见 WORKFLOW。

```lua
return {
    schema = 1,
    revision = "tuning-01",
    startingGold = 23,
    units = { scout = { damage = 11, interval = 0.50 } },
    waves = { [1] = { clearGold = 9, roster = { runner = 6 } } },
}
```

## 数值验证

规则层不依赖 `UnityEngine`，可以直接用 PowerShell 跑完整对局：

```powershell
pwsh -NoProfile -File tools/Test-EmberwatchCore.ps1   # 规则回归
pwsh -NoProfile -File tools/Probe-Balance.ps1         # 贪婪 AI 平衡探测
```

## 构建与发布

```powershell
pwsh -NoProfile -File tools/Build-Windows.ps1    # 出 Windows 构建
pwsh -NoProfile -File tools/Package-DLsite.ps1   # 打成 DLsite 投稿 ZIP
```

版本号唯一来源是 `ProjectSettings/build-config.yaml`。构建产物在 `Builds/Windows-<version>/`，
附 `build-info.txt` 与 xLua 许可文件；投稿包在 `Builds/release/`，打包脚本会自动解压并启动验证。

商店文案与投稿清单见 [`docs/DLsite/store-copy.md`](docs/DLsite/store-copy.md)。

## 素材

低多边形几何全部由 [`BattlefieldArt.cs`](Assets/Scripts/BattlefieldArt.cs) 在运行时用基础棱柱/宝石网格拼装，
不依赖外部模型资源。若后续替换为 Asset Store 免费模型，请保留来源与许可记录。

## 第三方

- [xLua](https://github.com/Tencent/xLua)（MIT），原始许可见 [`Assets/ThirdParty/xLua/LICENSE.TXT`](Assets/ThirdParty/xLua/LICENSE.TXT)
- 构建后的包内附带 `Third-Party-xLua.txt`

## 版权

本工程代码、配置与程序化美术均为原创，玩法类型（卡牌 + 塔防 + roguelite）属公共类型，未包含任何第三方商业游戏的
代码、美术、音频或数据。

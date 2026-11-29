# 余烬渡口 · Emberwatch

Windows x64 单机卡牌会战原型。玩家用手牌招募和强化部队，在渡口安排前后阵位，再派双方军团进入同一片低多边形 3D 战场。两军接近、寻敌、交火，直到一方全军溃败。

## 试玩

1. 双击 `Builds/Windows-0.2.0/Emberwatch.exe`，或解压 `Emberwatch-0.2.0-Windows-x64.zip` 后运行其中的 `Emberwatch.exe`。保留同目录的游戏数据和 DLL。
2. 选择底部手牌，点击阵位打出。可以先把鸣炉炮放在前排中间，两张灰槊卫放在它的两侧。部队牌会消耗金币和牌本身。
3. 部队牌也可打到同类一阶部队上，直接升二阶。点击已部署的部队可以移动或合成。淬火军令给选中部队提高伤害，渡口补给可补充士气和金币。
4. 点击「两军出阵」。会战结束后，从三张牌中选一张加入手牌，并获得一张援军牌。战败扣除军团士气，士气耗尽则结束。

## 配置和热更新

基础兵种、敌人、奖励和波次配置在 [emberwatch_balance.json](Assets/Resources/emberwatch_balance.json)。本地 Lua 补丁的起点是 [emberwatch_balance.lua](Assets/StreamingAssets/Patches/emberwatch_balance.lua)。补丁里的波次下标从 1 开始，兵种通过配置里的 `id` 匹配。

Unity 使用随包 Lua 文件启动。把同名文件放在 `Application.persistentDataPath/Patches/` 可覆盖随包版本。Windows 构建使用 `%USERPROFILE%\AppData\LocalLow\Emberwatch\Emberwatch\Patches\emberwatch_balance.lua`。

备战时点「读取 Lua 补丁」。空白首波立即应用，已开始的对局在下一局才切换。语法错误或数值越界沿用上次有效配置。补丁在本地执行，无网络下载步骤。

```lua
return {
    schema = 1,
    revision = "tuning-01",
    startingGold = 23,
    units = { scout = { damage = 14, interval = 0.45 } },
    waves = { [1] = { runners = 9 } },
}
```

xLua 使用 Tencent `v2.1.16_ndkr21b_with_win` 的运行时 C# 源码和 Lua 5.3 Windows x64 DLL。Unity 2021.2 及以上使用静态 `AssemblyBuilder.DefineDynamicAssembly` API。原始许可在 [LICENSE.TXT](Assets/ThirdParty/xLua/LICENSE.TXT)。[Tencent xLua 发行页](https://github.com/Tencent/xLua/releases/tag/v2.1.16_ndkr21b_with_win)

## Windows 构建

用 [Open Unity.cmd](Open%20Unity.cmd) 打开 Unity 6.3 LTS 6000.3.29f1 工程。可在 [Emberwatch 场景](Assets/Scenes/Emberwatch.unity) 中按 Play，或从菜单选择 **Emberwatch → Build Windows x64**。命令把编辑器和包管理器的临时文件写到项目的 `Builds/.unity-work`。 [Unity 官方发行页](https://unity.com/releases/editor/whats-new/6000.3.29f1)

构建产物位于 `Builds/Windows-0.2.0`。DLsite 候选 ZIP 使用整个输出目录，并附 xLua 许可。Windows 成品已用鼠标完成六场满士气通关，验证了双方主动进击、牌效生效及战后选牌。

纯 C# 战斗规则可用 PowerShell 7 运行 `tools/Test-EmberwatchCore.ps1`。

## 素材

首版低多边形几何由项目生成。下列免费资源可用于后续替换模型，导入时从 Unity 账户领取并保留来源记录。

- 中世纪装备和道具。 [STYLIZED Fantasy Armory](https://assetstore.unity.com/packages/3d/environments/fantasy/stylized-fantasy-armory-low-poly-3d-art-249203)
- 低面数人形。 [Low Poly Medieval Peasants](https://assetstore.unity.com/packages/3d/characters/humanoids/humans/low-poly-medieval-peasants-free-lowpoly-medieval-fantasy-series-122225)

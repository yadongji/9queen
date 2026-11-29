# 工程工作流

这份文档是 Emberwatch 的日常开发手册。目标：**任何改动都能快速验证、可复现出包、可热更**。

## 环境

| 项 | 值 |
|---|---|
| Unity | `6000.3.29f1`（`E:\Unity\6000.3.29f1\Editor\Unity.exe`） |
| 脚本后端 | Mono2x（`EmberwatchBuild` 自动设置） |
| 图形 API | Direct3D11（DLsite 单机分发兼容性最好） |
| 渲染 | 内置管线，低多边形几何全部由代码生成 |
| Lua | xLua 2.1.16 运行时源码 + Lua 5.3 原生 `xlua.dll` |
| 版本控制 | Git，仓库根即工程根 |

打开工程：双击 `Open Unity.cmd`（已把 Unity 的 Temp/UPM 缓存重定向到 `Builds/.unity-work`，不会污染系统盘）。

## 三条命令搞定日常

```powershell
# 1. 只做类型检查（秒级，不启动编辑器）
pwsh -NoProfile -File tools/Check-Compile.ps1

# 2. 只跑纯规则测试（不需要 Unity）
pwsh -NoProfile -File tools/Test-EmberwatchCore.ps1

# 3. 完整出包：类型检查 → 热更清单 → Unity 构建 → 产物校验
pwsh -NoProfile -File tools/Build-Windows.ps1

# 4. 打成 DLsite 投稿 ZIP（含说明、许可、解压启动冒烟测试）
pwsh -NoProfile -File tools/Package-DLsite.ps1

# 5. 自动打一场并抓图（商店素材/人工验收）
pwsh -NoProfile -File tools/Capture-Screens.ps1
```

`Check-Compile.ps1` 直接调用 Unity 自带的 Roslyn（`MonoBleedingEdge\lib\mono\4.5\csc.exe`），
引用 `NetStandard/ref/2.1.0` 与 `Managed/UnityEngine/*.dll`，把 `Assets/Scripts`、`Assets/ThirdParty`、
`Assets/Editor` 一起编译。**改完代码先跑它**，比等编辑器导入快一个数量级。

## 版本号只有一处

`ProjectSettings/build-config.yaml` 是唯一版本源。编辑器菜单 `Emberwatch → Build Windows x64`
和批处理构建都读它，产物目录自动变成 `Builds/Windows-<version>`。

改版本号只需改这一行：

```yaml
version: 0.3.0
```

构建会额外写出 `build-info.txt`（版本、Unity 版本、构建时间、体积），方便归档和投稿时核对。

## 构建产物

```
Builds/Windows-0.3.2/
  Emberwatch.exe
  Emberwatch_Data/
  UnityPlayer.dll
  Third-Party-xLua.txt     # xLua 许可，投稿必须随附
  build-info.txt           # 构建信息

Builds/release/
  Emberwatch_v0.3.2_Windows_x64.zip   # DLsite 投稿用，含中日文说明
```

`Builds/` 已加入 `.gitignore`，不进版本库。

## DLsite 投稿包

`tools/Package-DLsite.ps1` 会：

1. 校验构建目录完整性（exe、数据目录、xLua 许可）
2. 复制产物到 `Emberwatch/` 子目录
3. 放入 `README_ja.txt`、`README_zh.txt`、`version.txt`
4. 压缩为 `Builds/release/Emberwatch_v<version>_Windows_x64.zip`
5. **解压到临时目录并启动一次**，确认干净环境可运行

商店文案、标签建议、投稿清单见 [`docs/DLsite/store-copy.md`](docs/DLsite/store-copy.md)。

## 截图与验收

`tools/Capture-Screens.ps1` 通过 Win32 消息自动操作游戏：部署部队 → 开战 → 连续抓图。
格位坐标由游戏启动时写入 `Player.log`（`LogSlotPositions`），脚本按 1440×810 逻辑坐标换算，
所以换分辨率也不会点偏。

如需拍一张"多敌人"的战斗图，可临时放一份加大首波的 Lua 补丁到玩家目录，
截图后删掉即可（补丁不影响构建产物）。

## xLua 热更新

### 运行时链路

1. 启动时 `BalancePatch.TryLoad()` 依次查找：
   - `%USERPROFILE%\AppData\LocalLow\Emberwatch\Emberwatch\Patches\`（玩家/测试目录，优先）
   - `<游戏目录>\Emberwatch_Data\StreamingAssets\Patches\`（随包目录）
2. 目标目录若存在 `patch_manifest.json`，**先校验清单里每个文件的 SHA-256**；校验失败就跳过该目录，回退到下一份或内置配置。
3. 补丁用独立 `LuaEnv` 执行，产出 `Balance` 候选对象后**先构造一次 `RunState` 做完整校验**；数值越界、ID 重复、引用缺失的补丁会被拒绝。
4. 界面左下角显示当前补丁来源，例如 `xLua · base · 已验证`。

### 补丁格式

`Assets/StreamingAssets/Patches/emberwatch_balance.lua`：

```lua
return {
    schema = 1,
    revision = "tuning-01",
    startingGold = 23,
    units = { scout = { damage = 11, interval = 0.50 } },
    enemies = { brute = { armor = 20 } },
    waves = {
        [1] = { clearGold = 9, roster = { runner = 6, charger = 2 } },
        [8] = { healthScale = 1.4 },
    },
}
```

- 波次下标**从 1 开始**，对应配置里第 N 波。
- 单位/敌人按 **id** 匹配，不按数组顺序。
- 省略的字段沿用 JSON 基础配置。
- `schema` 必须为 `1`。

### 出热更包

编辑器菜单 `Emberwatch → Hotfix → Export Patch Package`，或在批处理里调用：

```
Unity -batchmode -quit -projectPath <工程> -executeMethod Emberwatch.HotfixManifest.ExportPackage
```

产物：`Builds/patches/emberwatch-patch-<version>.zip`，内含 `.lua` 与 `patch_manifest.json`。

玩家侧安装方式：把 zip 解压到 `%USERPROFILE%\AppData\LocalLow\Emberwatch\Emberwatch\Patches\`，重启游戏。

### 三个菜单项

| 菜单 | 作用 |
|---|---|
| `Emberwatch → Hotfix → Rebuild Patch Manifest` | 扫描 Patches 目录，重算 SHA-256 清单 |
| `Emberwatch → Hotfix → Verify Patches` | 校验现有清单与文件是否一致 |
| `Emberwatch → Hotfix → Export Patch Package` | 重建清单并打包 zip |

## 目录约定

```
Assets/
  Editor/           构建与热更工具（不进运行时）
  Scripts/          纯 C# 规则 + Mono 表现层
    RunState.cs       数据模型与战斗模拟（无 UnityEngine 依赖）
    ArmyCards.cs      手牌、费用、奖励池
    BalancePatch.cs   xLua 补丁加载与校验
    BattlefieldArt.cs 低多边形场景/单位/敌人程序化建模
    EmberwatchGame.cs IMGUI 界面与表现同步
  Resources/        emberwatch_balance.json（基础配置）
  StreamingAssets/Patches/  Lua 补丁与清单
  ThirdParty/xLua/  xLua 运行时源码
  Plugins/x86_64/   xlua.dll（原生）
tools/              不依赖编辑器的脚本（类型检查、测试、构建、平衡探测）
ProjectSettings/build-config.yaml  唯一版本源
```

**规则层不依赖 `UnityEngine`**，这是 `Test-EmberwatchCore.ps1` 能用纯 PowerShell 跑完整对局的原因，也是做数值迭代最快的路径。

## 日常改动流程

1. 改代码 → `tools/Check-Compile.ps1`
2. 改数值/规则 → `tools/Test-EmberwatchCore.ps1`
3. 调平衡 → `tools/Probe-Balance.ps1`（用贪婪 AI 反复推演，看通关率与逐波击杀）
4. 要出包 → 改 `build-config.yaml` 的 version → `tools/Build-Windows.ps1`
5. 要热更 → 改 Lua → `Export Patch Package`

## 已知约束

- **单机、无服务器**：存档、补丁、配置全在本地，没有账号与联网校验。
- `xlua.dll` 是原生库，必须随包分发；`Third-Party-xLua.txt` 不能漏。
- 场景 `Assets/Scenes/Emberwatch.unity` 几乎是空的，游戏对象全部由
  `RuntimeInitializeOnLoadMethod` 在启动时创建。改场景要小心，别把自动启动逻辑弄丢。
- `Builds/.unity-work` 是 Unity 的临时工作区，可随时删除，下次构建会重建。

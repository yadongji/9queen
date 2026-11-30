# 迁移到另一台电脑

工程体积很小：受版本控制的文件只有约 **1.2 MB**（`Library/`、`Builds/` 都是可再生的，不迁移）。

## 一、需要拷贝的东西

整个 `Emberwatch-迁移包` 文件夹（两个文件 + 本说明）：

| 文件 | 用途 |
|---|---|
| `Emberwatch-source-v0.3.2.zip` | 源码快照，0.46 MB。解压即是一个可直接用 Unity 打开的工程 |
| `emberwatch-history.bundle` | 完整 Git 历史，0.46 MB。想保留提交记录就用它克隆 |
| `SHA256SUMS.txt` | 校验值，拷完后可核对 |

**二选一即可**：只要源码就用 zip；想要提交历史就用 bundle。

拷贝方式随你——U 盘、网盘、局域网共享都行。我这边没有可用的云端上传凭据，所以没法直接替你传到网盘。

## 二、新电脑上装 Unity

工程使用的版本：**Unity 6000.3.29f1**（Unity 6.3 LTS）

### 方式 A：官方直链（最快，约 4 GB）

<https://download.unity3d.com/download_unity/96d2fe17529c/Windows64EditorInstaller/UnitySetup64-6000.3.29f1.exe>

已实测该链接可用（HTTP 200，约 4010 MB）。装完直接是编辑器，不需要 Hub。

### 方式 B：Unity Hub

1. 搜 **Unity Hub** 下载安装
2. 登录 Unity 账号（个人免费版即可）
3. `Installs → Install Editor → Archive → 6000.3.29f1`
4. 模块只勾 **Windows Build Support** 即可（本工程用 Mono 后端、内置渲染管线，不需要 IL2CPP）

### 搜索关键词

如果上面两个都打不开，用这些词去搜：

- `Unity 6000.3.29f1 download`
- `Unity 6.3 LTS archive download`
- `UnitySetup64-6000.3.29f1`
- 发布说明页：<https://unity.com/releases/editor/whats-new/6000.3.29f1>

### 还需要装的东西

| 依赖 | 说明 |
|---|---|
| PowerShell 7 | 跑 `tools/*.ps1` 需要（`pwsh`）。Windows 自带的是 5.1，不够用 |
| 无需 .NET SDK | 类型检查用的是 Unity 自带的 Roslyn |
| 无需 Unity Hub | 方式 A 装完就能直接用 |

PowerShell 7 安装：`winget install Microsoft.PowerShell` 或搜 `PowerShell 7 msi`。

## 三、新电脑上的操作步骤

### 1. 解压 / 克隆

**用 zip：**
```powershell
Expand-Archive .\Emberwatch-source-v0.3.2.zip -DestinationPath D:\Dev\Emberwatch
```

**用 bundle（保留历史）：**
```powershell
git clone .\emberwatch-history.bundle D:\Dev\Emberwatch
cd D:\Dev\Emberwatch
git remote remove origin      # 之后接自己的远端
```

### 2. 打开工程

双击工程根目录的 **`Open Unity.cmd`**。

它会自动在下列位置找 Unity 6000.3.29f1：
- 环境变量 `UNITY_EDITOR_PATH`
- `E:\Unity`、`D:\Unity`、`C:\Unity`
- `C:\Program Files\Unity\Hub\Editor`
- `%LOCALAPPDATA%\Unity\Hub\Editor`

找不到时，直接设环境变量再运行：

```powershell
$env:UNITY_EDITOR_PATH = 'C:\Program Files\Unity\Hub\Editor\6000.3.29f1\Editor\Unity.exe'
.\Open Unity.cmd
```

也可以在 Unity Hub 里 `Add → Add project from disk` 选工程目录。

### 3. 验证环境

首次打开会导入资源，等它跑完。然后开一个终端：

```powershell
cd D:\Dev\Emberwatch

# 类型检查（秒级，不启动编辑器；会自动找到 Unity）
pwsh -NoProfile -File tools\Check-Compile.ps1

# 纯规则测试（不需要 Unity）
pwsh -NoProfile -File tools\Test-EmberwatchCore.ps1
```

两条都通过，说明环境没问题。预期输出分别是 `编译通过。` 和 `Emberwatch core checks passed.`。

### 4. 试玩

Unity 里按 **Play**。注意两点：

- Hierarchy 里只有一个 `Emberwatch` 对象是正常的，整个 3D 场景是运行时生成的
- 编辑器里按 Esc 不会停止运行，用 Play 按钮退出

## 四、常见问题

**`找不到 Unity 编辑器`**
设 `UNITY_EDITOR_PATH` 环境变量，或在 `tools\UnityPath.ps1` 的 `$roots` 里加上你的安装目录。

**`Add-Type` 报找不到 System.Text.Json**
`Test-EmberwatchCore.ps1` 需要 PowerShell 7。用 `pwsh` 而不是 `powershell`。

**导入后脚本报错找不到 XLua**
检查 `Assets\Plugins\x86_64\xlua.dll` 在不在。它在版本控制里，正常不会丢。

**想重新出包**
```powershell
pwsh -NoProfile -File tools\Build-Windows.ps1      # 构建
pwsh -NoProfile -File tools\Package-DLsite.ps1     # 打投稿包
```

**版本号在哪改**
`ProjectSettings/build-config.yaml` 的 `version:` 一行，构建脚本和打包脚本都读它。

## 五、不需要迁移的内容

| 目录 | 说明 |
|---|---|
| `Library/` | Unity 缓存，新机器首次打开会自动重建（约 1 分钟） |
| `Builds/` | 构建产物与日志，545 MB。要保留成品的话单独拷 `Builds/release/` 即可 |
| `Temp/`、`Logs/`、`obj/` | 临时文件 |

## 六、如果想用 Git 远端

新机器上：

```powershell
git remote add origin <你的仓库地址>
git push -u origin main
```

或者在本机配好凭据后把远端地址给我，我可以帮你推上去（不会保存你的密钥）。

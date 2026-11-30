# 聊天模组回归测试

在 Windows 上使用 PowerShell 7、.NET 9 SDK、Godot 4.5.1 .NET 控制台程序和本机的游戏安装。先将待测 ZIP 解压到临时目录。在仓库根目录运行以下命令，替换为本机路径。

```powershell
./tests/run.ps1 -Sts2Dir 'D:\SteamLibrary\steamapps\common\Slay the Spire 2' `
    -Godot 'D:\Tools\Godot_v4.5.1-stable_mono_win64_console.exe' `
    -TypingDll 'D:\Temp\release\typing\typing.dll' `
    -ModConfigDll 'D:\Temp\ModConfig\ModConfig.dll'
```

脚本用传入的 DLL 构建三个测试工程，并在各自的 Godot 测试场景运行。每次运行单独创建配置目录。进程超时、异常退出或缺少完成标记均视为失败。控制台会输出日志目录，也可以用 `-ResultsDir` 指定目录。

| 工程 | 验证场景 |
| --- | --- |
| ui | 聊天与外部输入框、游戏弹窗、表情选择器、拖动和快捷键之间的输入归属。提供可选的 ModConfig DLL 后，会再启动一次进程，验证已保存的组合键、即时改键和解绑。 |
| items | 卡牌升级预览、同名和第三方模型、混合及失效链接、多语言字符和光标、商店点击、遗物图鉴的可见性。 |
| network | 使用游戏的主机和客户端服务以及进程内传输，验证两名客户端收发、进入战斗、房间切换、断线及重试。部分测试会主动令传输失败，日志会出现对应的预期警告。 |

### 发行版整局与读档

在 Windows 游戏发行版上可运行以下命令。脚本创建游戏副本、独立存档和测试探针，禁用 Steam 和 Sentry，调用游戏自带的 AutoSlayer。它检查胜利返回主菜单的日志及退出码，并在结束后清理游戏副本。保留的临时目录里有测试存档和日志。

```powershell
./tests/fullrun/run.ps1 -Sts2Dir $env:Sts2Dir -PackageDir 'D:\Temp\release\typing' -Mode standard
```

`-Mode` 也支持 `dread` 和 `blitz`。要验证中途存档，使用 `-Mode resume -Profile <测试存档的 default/1 目录>`。该模式复制已有测试档，在主菜单点击继续，进房后通过键盘输入并验证聊天回显。跨机器 Steam 传输与第三方模组组合需要在对应环境验证。

使用 `-Mode shop` 可单独验证普通商店。脚本进入真实商店场景，给测试角色足够的金币，在卡牌、药水和遗物上分别按下并松开 Alt+鼠标左键，检查聊天中的商品名称、消息数、金币和库存。

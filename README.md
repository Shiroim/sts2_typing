# sts2_typing

An in-game chat mod for [Slay the Spire 2](https://store.steampowered.com/app/646570/Slay_the_Spire_2/). Send messages in real time, share Emoji, and insert cards, relics, potions, and powers as interactive links.

![Chat interface](preview_chat.png)
![In-game preview](preview_gameplay.png)

## Features

- **Chat panel** — Floats in the corner of the screen and fades out when idle
- **Item links** — `Alt + Left-click` any item to insert a hoverable link into chat
- **Item autocomplete** — Type `@` in the input box to search cards, relics, potions, and powers by name; select a result to insert the link automatically
- **Emoji picker** — 18 built-in icons via [Lucide](https://lucide.dev)
- **Multiplayer sync** — Messages broadcast to all connected players over the built-in network
- **Keyboard-first** — `Enter` to open/send, `Esc` to close; open key is rebindable via [ModConfig](https://github.com/xhyrzldf/ModConfig-STS2)
- **Localized** — Automatically follows the game language; 15 languages supported

## Keybindings

| Action | Key |
|---|---|
| Open chat | `Enter` by default, configurable via ModConfig |
| Send while editing | `Enter` or keypad `Enter` |
| Close chat or Emoji picker | `Esc` |
| Share hovered item | `Alt + Left-click` |
| Search items by name | Type `@` in the input box |
| Open Emoji picker | Click the Emoji button in the input box |

## Installation

1. Download `typing.zip` from the [latest release](https://github.com/Shiroim/sts2_typing/releases/latest)
2. Extract into the game's `mods` folder:
   ```
   <Steam library>/steamapps/common/Slay the Spire 2/mods/
   ```
3. Launch the game and enable the mod in the Mod menu

For a manual update, replace `typing.json` and `typing.dll` in the existing mod folder. Keep one copy of Typing in `mods/`. Workshop subscribers can update through Steam.

## Building from Source

**Requirements**

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0). The project restores Godot.NET.Sdk 4.5.1 from NuGet.
- A copy of Slay the Spire 2

**Steps**

1. Clone this repository
2. Set the `Sts2Dir` environment variable to your Steam game directory.
3. Run `dotnet build typing.csproj -c ExportRelease`. The build copies `typing.dll` and `typing.json` to `mods/typing/`.
4. To build a package while using a Workshop installation, add `-p:DeployMod=false`. Package the DLL from `.godot/mono/temp/bin/ExportRelease/` alongside the repository's `typing.json`.

Run the [regression suites](tests/README.md) against the packaged DLL before releasing.

## Item Link Format

Links are encoded as `{{type:id}}` in message text and rendered as styled interactive spans:

| Type | Example |
|---|---|
| Card | `{{card:CARD.STRIKE_IRONCLAD:0}}` |
| Potion | `{{potion:POTION.FIRE_POTION}}` |
| Relic | `{{relic:RELIC.BURNING_BLOOD}}` |
| Power / Creature | Auto-inserted via `Alt + Left-click` |

## License

[MIT License](LICENSE). Icons from [Lucide](https://lucide.dev) (ISC License).

*This mod is not affiliated with or endorsed by MegaCrit.*

---

# sts2_typing

适用于 [Slay the Spire 2](https://store.steampowered.com/app/646570/Slay_the_Spire_2/) 的游戏内聊天 Mod。支持实时发送消息、分享 Emoji，并可将卡牌、遗物、药水、能力以可交互链接的形式插入聊天。

![聊天界面](preview_chat.png)
![游戏内效果](preview_gameplay.png)

## 功能

- **聊天面板** — 悬浮于屏幕角落，不操作时自动淡出，不影响游戏体验
- **物品链接** — `Alt + 左键` 任意物品，在聊天中生成带悬停预览的可点击链接
- **物品自动补全** — 在输入框中输入 `@` 后按名称搜索卡牌、遗物、药水和能力；选中结果后自动插入链接
- **Emoji 面板** — 内置 18 个 Emoji（由 [Lucide](https://lucide.dev) 提供）
- **多人同步** — 消息通过游戏内置网络广播给所有在线玩家
- **键盘操作** — `Enter` 打开 / 发送，`Esc` 关闭；打开键可通过 [ModConfig](https://github.com/xhyrzldf/ModConfig-STS2) 自定义绑定
- **多语言** — 自动跟随游戏语言，支持 15 种语言

## 快捷键

| 操作 | 按键 |
|---|---|
| 打开聊天 | 默认为 `Enter`，可通过 ModConfig 修改 |
| 编辑时发送 | `Enter` 或小键盘回车 |
| 关闭聊天框或 Emoji 选择器 | `Esc` |
| 分享当前悬停的物品 | `Alt + 左键` |
| 按名称搜索物品 | 在输入框中输入 `@` |
| 打开 Emoji 选择器 | 点击输入框内的 Emoji 按钮 |

## 安装

1. 从 [最新 Release](https://github.com/Shiroim/sts2_typing/releases/latest) 下载 `typing.zip`
2. 解压到游戏的 `mods` 文件夹：
   ```
   <Steam库路径>/steamapps/common/Slay the Spire 2/mods/
   ```
3. 启动游戏，在 Mod 菜单中启用

手动更新时，在原模组文件夹内替换 `typing.json` 和 `typing.dll`。`mods/` 下只保留一份 Typing。工坊订阅用户可直接通过 Steam 更新。

## 从源码构建

**环境要求**

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)。项目会从 NuGet 还原 Godot.NET.Sdk 4.5.1。
- Slay the Spire 2 游戏本体

**步骤**

1. 克隆本仓库
2. 将环境变量 `Sts2Dir` 设为 Steam 游戏安装目录。
3. 执行 `dotnet build typing.csproj -c ExportRelease`。构建会将 `typing.dll` 和 `typing.json` 复制到 `mods/typing/`。
4. 已订阅工坊版、只需打包时，在构建命令后加上 `-p:DeployMod=false`。将 `.godot/mono/temp/bin/ExportRelease/` 中的 DLL 与仓库里的 `typing.json` 一起打包。

发布前可针对待发布 DLL 运行[回归测试](tests/README.md)。

## 物品链接格式

消息中以 `{{type:id}}` 编码，渲染为带样式的可交互文字：

| 类型 | 示例 |
|---|---|
| 卡牌 | `{{card:CARD.STRIKE_IRONCLAD:0}}` |
| 药水 | `{{potion:POTION.FIRE_POTION}}` |
| 遗物 | `{{relic:RELIC.BURNING_BLOOD}}` |
| 能力 / 目标生物 | 通过 `Alt + 左键` 自动插入 |

## 开源协议

[MIT License](LICENSE)。图标来自 [Lucide](https://lucide.dev)（ISC License）。

*本 Mod 与 MegaCrit 官方无关，亦未获得官方背书。*

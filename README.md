# Music Discord RPC

### Features

* Sync playback from NetEase Cloud Music or QQ Music to Discord [Rich Presence](https://discord.com/developers/docs/rich-presence/overview).<br>
  将网易云音乐或 QQ 音乐的播放动态同步到 Discord Rich Presence。
* Show playback status and progress in real time.<br>
  实时显示播放状态和进度。
* The Discord member list shows the current song title by default. Turn on `Lyrics (Experimental)` in the tray menu to show the current lyric in your activity and the member list whenever a line matches. The member list shows the song title when no line matches. Lyric-only updates are sent at most once every 2.5 seconds. Discord does not support scrolling text in this status.<br>
  Discord 成员列表默认显示当前歌名。在托盘菜单开启 `Lyrics (Experimental)` 后，Discord 活动和成员列表会显示当前歌词。没有匹配歌词时，成员列表仍显示歌名。歌词逐句替换，单纯的歌词变化约每 2.5 秒最多推送一次。Discord 的状态显示不支持跑马灯动画。
* Launching a newer version automatically closes older running copies and updates the startup path if AutoStart is enabled. An equal or newer running version keeps running.<br>
  启动新版会自动接管运行中的旧版，并在已开启自启时更新自启路径。已运行的同版或更高版本会继续运行。

### Requirements

Requires [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0).<br>
需要安装 [.NET 10 桌面运行时 (x64)](https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0)。

For older versions, use the `2.X` branch.<br>
旧版请使用 `2.X` 分支。

### AutoStart

Launch at startup is enabled on first run. You can turn it on or off at any time using `AutoStart` in the system tray menu.<br>
首次启动时默认开启开机自启，之后可随时通过系统托盘菜单中的 `AutoStart` 开关切换。

### Screenshots

<img src=".github/NetEase.png" alt="NetEase Cloud Music" width="50%" /><img src=".github/Tencent.png" alt="QQ Music" width="50%" />

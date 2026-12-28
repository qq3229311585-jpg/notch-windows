# Windows 版刘海（试用中）

同一份代码：Mac 上试功能，Windows 上正式用。

- `Core`：提醒什么时候弹、两个选项、认播放软件。不碰界面，都有测试。
- `App`：弹窗。`App/Platform` 里是两个系统各写一份的部分。
- `Shots`：不开窗口，把每一步画成图。

常用：`dotnet test Tests`，`zsh 试用.sh`。

打 Windows 版：`dotnet publish App -f net10.0-windows10.0.19041.0 -r win-x64 -c Release --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o out/windows`

还没接：语音、AI、iCloud 日历、提示音、开机自启。

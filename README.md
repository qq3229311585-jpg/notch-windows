# Windows 版刘海（试用中）

同一份代码：Mac 上试功能，Windows 上正式用。

- `Core`：提醒什么时候弹、记下的事、连千问（语音和 AI）、跟 iCloud 日历对、选项、认播放软件。不碰界面，都有测试。
- `Core/Voice`：给 AI 的提示词和工具。改一个字都要用 `Try` 重新考。
- `App`：弹窗。`App/Platform` 里是两个系统各写一份的部分。
- `Try`：连网考 AI，考题在 `Try/考题.json`，用法写在 `Try.cs` 开头。
- `Shots`：不开窗口，把每一步画成图。

苹果账户连不上时，`zsh 试苹果密码.sh` 能单独试账户和密码。账户要填完整的邮箱：手机号没通过（401）；账户不存在时苹果回 403。

常用：`dotnet test Tests`，`zsh 做试用版.sh`（改了代码以后），`zsh 试用.sh`。

语音是 `qwen3-asr-flash`，AI 是 `deepseek-v4.1-flash`，都在千问平台，一把密钥。密钥和 App 专用密码都在菜单「设置」里填，存在钥匙串（Windows 是凭据管理器）。没在设置里填过密钥，就用以前的 `Application Support/Notch/key.txt`。

日程和提醒的分法：过了那个点就过去了的是日程，没做还得补的是提醒；用户说了就听用户的。

打 Windows 版：`zsh 打Windows包.sh`，在 `out/Notch-Windows.zip`，里面有自己的千问密钥；给别人用加 `--没密钥`，在 `out/Notch-Windows-NoKey.zip`；公开上传只能用 `--公开`（不带密钥，也不带苹果的声音），在 `out/Notch-Windows-Public.zip`。出错记在那台电脑的 `%AppData%\Notch\log.txt`

记下的事在本机 `events.json`，连了苹果日历就两边对，规矩写在 `ICLOUD.md`。手机日历里别的事只提醒，不改，也不发给 AI。

弹窗上两指往上滑：现在不想管，先放着：不再弹，留在清单里，等说做完了或者改时间。改和删先问一声：回车是同意，点叉、Esc、往上滑、等线走完都是不动。

平时是屏幕顶上浮着的一颗药丸，放着东西时露出来。Mac 试用挂在菜单栏下面，跟 Windows 上一样；加 `--notch` 是贴着真刘海、从刘海里长出来的样子（没有药丸）。设计都写在 `DESIGN.md`。

说话是按住 Ctrl+L，两个系统一样；开着时别的软件收不到 Ctrl+L。

到 Windows 上要看：Ctrl+L 拦得住、松得开；麦克风、提示音、正在播放、哪个软件在出声（`WindowsEars`：听声音、取图标、回到窗口）、存密码、开机自启都没在 Windows 上跑过。

测试版：`zsh 打Windows包.sh --测试`，日志记得细，菜单多「刚才不对劲」「打开日志」。取日志：`Notch.exe --log --last 5`（还有 `--from`、`--to`、`--find`、`--marks`），写到 `%AppData%\Notch\log-out.txt`，用法在 `Core/LogQuery.cs`。

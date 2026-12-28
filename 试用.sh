#!/bin/zsh
# 在 Mac 上试用，药丸挂在菜单栏下面，跟 Windows 上一样（后面加 --notch 是贴着真刘海的样子）：先退出 Boring Notch，试完自动打开它。按 Control+C 结束。
cd "${0:A:h}" || exit 1
app=$PWD/out/mac/Notch.app
# 上次的还开着就先关掉，不然 open 只会把旧的又叫出来。
if pkill -f "$app/Contents/MacOS/Notch"; then
  while pgrep -qf "$app/Contents/MacOS/Notch"; do sleep 0.2; done
  sleep 2 # 上次的脚本这时会把 Boring Notch 开回来，等它开好再关
fi
# 上次开着的时候做好的新版，现在换上。
[[ -d out/mac-next/Notch.app ]] && rm -rf out/mac && mv out/mac-next out/mac
was=0
pgrep -qf '/Boring Notch.app/Contents/MacOS/' && was=1
osascript -e 'tell application "Boring Notch" to quit' >/dev/null 2>&1
trap 'pkill -f "$app/Contents/MacOS/Notch"; (( was )) && open -g "/Applications/Boring Notch.app"' EXIT
trap 'exit 0' INT TERM
print "按住 Ctrl+L 说话，说完松手。头一次会问能不能用麦克风，点允许，再说一次。"
print "苹果账户、密钥都在「设置」里填：再双击一次图标，或者点菜单栏的小图标。"
print "试完按 Control+C。"
# --args 后面的才交给软件，不然 open 会当成自己的参数。
open -W "$app" --args "$@"

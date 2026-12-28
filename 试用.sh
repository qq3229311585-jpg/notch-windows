#!/bin/zsh
# 在 Mac 上试用：先退出 Boring Notch，试完自动打开它。按 Control+C 结束。
cd "${0:A:h}" || exit 1
osascript -e 'tell application "Boring Notch" to quit' >/dev/null 2>&1
trap 'open -g "/Applications/Boring Notch.app"' EXIT
trap 'exit 0' INT TERM
print "两秒后弹一条假的「取快递」。按住 Option+Z 试快捷键。试完按 Control+C。"
./out/mac/Notch --demo

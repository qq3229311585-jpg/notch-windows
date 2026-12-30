#!/bin/zsh
# 打一个拷过去就能用的 Windows 包，在 out/Notch-Windows.zip。
# 默认带上自己的千问密钥，只给自己用；给别人用、要上传时加 --没密钥，在 out/Notch-Windows-NoKey.zip。
# 日志记得细的测试版加 --测试，不带密钥，在 out/Notch-Windows-Test.zip。
# 公开给所有人下载的加 --公开，不带密钥也不带苹果的声音，在 out/Notch-Windows-Public.zip。
set -e
cd "${0:h}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export to=out/Notch-Windows
[[ $1 == --没密钥 ]] && to=out/Notch-Windows-NoKey
trial=false
[[ $1 == --测试 ]] && to=out/Notch-Windows-Test && trial=true
public=false
[[ $1 == --公开 ]] && to=out/Notch-Windows-Public && public=true
rm -rf $to $to.zip
$public || zsh 取苹果声音.sh
dotnet publish App -f net10.0-windows10.0.19041.0 -r win-x64 -c Release --self-contained \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:Trial=$trial -p:Public=$public -o $to
# 两个查崩溃用的大文件，用不上。
rm -f $to/*.pdb
# 只带密钥那一行。
[[ $1 == --没密钥 || $1 == --测试 || $1 == --公开 ]] || grep -m1 -oE 'sk-[^[:space:]]+' "$HOME/Library/Application Support/Notch/key.txt" > $to/key.txt
python3 - <<'P'
import os, zipfile
root = os.environ['to']
text = open('Windows说明.txt', encoding='utf-8').read()
if not os.path.exists(f'{root}/key.txt'):
    with_key = 'key.txt 是你的千问密钥，第一次打开时要跟 Notch.exe 放在一起。这个文件夹不要发给别人。'
    assert with_key in text
    text = text.replace(with_key, '第一次打开会跳出设置，把千问密钥粘进去，按回车。')
if root.endswith('Test'):
    text += open('测试版说明.txt', encoding='utf-8').read()
# 记事本要这样才不乱码。
open(f'{root}/说明.txt', 'w', encoding='utf-8-sig', newline='\r\n').write(text)
with zipfile.ZipFile(root + '.zip', 'w', zipfile.ZIP_DEFLATED) as z:
    for name in sorted(os.listdir(root)):
        z.write(f'{root}/{name}', f'Notch/{name}')
P
ls -lh $to $to.zip

#!/bin/zsh
# 打一个拷过去就能用的 Windows 包，在 out/Notch-Windows.zip。
# 默认带上自己的千问密钥，只给自己用；给别人用时加 --没密钥。
set -e
cd "${0:h}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
rm -rf out/Notch-Windows out/Notch-Windows.zip
dotnet publish App -f net10.0-windows10.0.19041.0 -r win-x64 -c Release --self-contained \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o out/Notch-Windows
# 两个查崩溃用的大文件，用不上。
rm -f out/Notch-Windows/*.pdb
# 只带密钥那一行。
[[ $1 == --没密钥 ]] || grep -m1 -oE 'sk-[^[:space:]]+' "$HOME/Library/Application Support/Notch/key.txt" > out/Notch-Windows/key.txt
python3 - <<'P'
import os, zipfile
root = 'out/Notch-Windows'
text = open('Windows说明.txt', encoding='utf-8').read()
# 记事本要这样才不乱码。
open(f'{root}/说明.txt', 'w', encoding='utf-8-sig', newline='\r\n').write(text)
with zipfile.ZipFile(root + '.zip', 'w', zipfile.ZIP_DEFLATED) as z:
    for name in sorted(os.listdir(root)):
        z.write(f'{root}/{name}', f'Notch/{name}')
P
ls -lh out/Notch-Windows out/Notch-Windows.zip

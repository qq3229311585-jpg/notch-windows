#!/bin/zsh
# 做出 Mac 上试用的 out/mac/Notch.app。
set -e
cd "${0:A:h}"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
# 正开着就先放旁边，下次打开 试用.sh 时换上。
to=out/mac
pgrep -qf "$PWD/out/mac/Notch.app/Contents/MacOS/Notch" && to=out/mac-next
app=$to/Notch.app
rm -rf $to out/mac-build
dotnet publish App -f net10.0 -r osx-arm64 -c Release --self-contained -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o out/mac-build -v q --nologo
mkdir -p $app/Contents/MacOS $app/Contents/Resources
cp App/Icon.icns $app/Contents/Resources/
mv out/mac-build/Notch $app/Contents/MacOS/
rm -rf out/mac-build
cat > $app/Contents/Info.plist <<'P'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>local.notch.trial</string>
<key>CFBundleName</key><string>Notch</string>
<key>CFBundleExecutable</key><string>Notch</string>
<key>CFBundleIconFile</key><string>Icon</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>0.3</string>
<key>LSMinimumSystemVersion</key><string>14.0</string>
<key>LSUIElement</key><true/>
<key>NSHighResolutionCapable</key><true/>
<key>NSMicrophoneUsageDescription</key><string>按住 Ctrl+L 时录下你说的话，松手就停。</string>
</dict></plist>
P
# 用这台电脑上现成的证书签名，重做以后不用再问一遍麦克风。没有证书就临时签一个。
id=$(security find-identity -v -p codesigning | awk 'NR==1 && $2 ~ /^[0-9A-F]+$/ {print $2}')
codesign --force --sign "${id:--}" $app 2>/dev/null
codesign --verify $app && print "做好了：$app"

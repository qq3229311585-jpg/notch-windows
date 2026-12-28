#!/bin/zsh
# Windows 版的提示音跟 Mac 刘海用同样的原声：从这台 Mac 的系统里转成 wav，打进 Windows 包。
# 声音是苹果的，只给自己人用，不进 git；要是哪天公开发布，得换掉。
set -e
cd "${0:h}"
to=App/Sounds/Apple; mkdir -p $to
tones=/System/Library/PrivateFrameworks/ToneLibrary.framework/Versions/A/Resources/AlertTones/EncoreInfinitum
for from in /System/Library/Sounds/Glass.aiff /System/Library/Sounds/Submarine.aiff $tones/Droplet-EncoreInfinitum.caf; do
    name=${from:t:r}
    [[ -f $to/$name.wav ]] || afconvert -f WAVE -d LEI16 $from $to/$name.wav
done

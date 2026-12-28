#!/usr/bin/env python3
"""合成 Windows 上勾掉时的水滴声（Mac 用系统自带的）。

用法（要装 numpy）：python3 tools/sounds.py
写出 App/Sounds/Drop.wav：48 kHz、16 位、单声道。
"""
import wave
from pathlib import Path

import numpy as np

RATE = 48000
LENGTH = 0.35


def drop(start, low, high, loud, decay):
    """一滴：音高 50 毫秒内从 low 升到 high 再停住，音量指数衰减。"""
    t = np.arange(int(RATE * (LENGTH - start))) / RATE
    rise = np.sin(np.clip(t / 0.05, 0, 1) * np.pi / 2)
    # 频率在变，相位要一点一点累加。
    phase = 2 * np.pi * np.cumsum(low + (high - low) * rise) / RATE
    attack = np.sin(np.clip(t / 0.006, 0, 1) * np.pi / 2) ** 2
    out = np.zeros(int(RATE * LENGTH))
    out[-len(t):] = loud * np.sin(phase) * attack * np.exp(-t / decay)
    return out


sound = drop(0, 600, 1300, 1, 0.055) + drop(0.07, 900, 1700, 0.18, 0.03)
# 尾巴收到正好是零，结束时才不会咔一下。
tail = int(RATE * 0.04)
sound[-tail:] *= np.cos(np.linspace(0, np.pi / 2, tail)) ** 2
sound[-1] = 0
sound *= 0.8 / np.abs(sound).max()

path = Path(__file__).resolve().parent.parent / "App" / "Sounds" / "Drop.wav"
with wave.open(str(path), "wb") as f:
    f.setnchannels(1)
    f.setsampwidth(2)
    f.setframerate(RATE)
    f.writeframes(np.round(sound * 32767).astype("<i2").tobytes())

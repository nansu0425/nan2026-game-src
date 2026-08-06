"""Generate the Monk combat SFX set from project-owned source layers.

The original Dark Knight and Sorceress clips are only read.  Every output is
rendered as a new 48 kHz, mono, 16-bit WAV under Assets/Audio/Monk/Skills.
Only NumPy and Python's standard library are required.
"""

from __future__ import annotations

import math
import wave
from pathlib import Path

import numpy as np


SAMPLE_RATE = 48_000
ROOT = Path(__file__).resolve().parents[2]
OUTPUT_DIR = ROOT / "Assets" / "Audio" / "Monk" / "Skills"
RNG = np.random.default_rng(20260807)


SOURCE = {
    "swing_1": ROOT / "Assets/Audio/SoundRack_SwordsBlades/Knight_Swing1.wav",
    "swing_2": ROOT / "Assets/Audio/SoundRack_SwordsBlades/Knight_Swing2.wav",
    "dash": ROOT / "Assets/Audio/Freesound_Nox_PlayerDodge/Knight_Dodge2.wav",
    "dash_echo": ROOT / "Assets/Audio/Freesound_Nox_PlayerDodge/Knight_Dodge3.wav",
    "lightning_cast": ROOT / "Assets/Audio/HoveAudio_LightningMagic/Sorceress_ChainLightning_Cast_01.wav",
    "lightning_hit": ROOT / "Assets/Audio/HoveAudio_LightningMagic/Sorceress_ChainLightning_Hit_01.wav",
    "ice_cast": ROOT / "Assets/Audio/TomMusic_FantasySFX/Sorceress_IceNova_Cast_01.wav",
    "ice_freeze": ROOT / "Assets/Audio/TomMusic_FantasySFX/Sorceress_IceNova_Freeze_01.wav",
    "e_lightning_cast": ROOT / "Assets/Audio/HoveAudio_LightningMagic/Sorceress_ChainLightning_Cast_03.wav",
    "e_lightning_hit": ROOT / "Assets/Audio/HoveAudio_LightningMagic/Sorceress_ChainLightning_Hit_04.wav",
    "e_lightning_bounce": ROOT / "Assets/Audio/HoveAudio_LightningMagic/Sorceress_ChainLightning_Bounce_03.wav",
    "e_ice_cast": ROOT / "Assets/Audio/TomMusic_FantasySFX/Sorceress_IceNova_Cast_02.wav",
    "e_ice_freeze": ROOT / "Assets/Audio/TomMusic_FantasySFX/Sorceress_IceNova_Freeze_02.wav",
    "e_slam": ROOT / "Assets/Audio/Freesound_PlayerSkills/Knight_ESlam_Tight.wav",
    "e_dark_charge": ROOT / "Assets/Audio/Freesound_PlayerSkills/Knight_HeavyCharge_Dark.wav",
    "e_meteor_impact": ROOT / "Assets/Audio/TomMusic_FantasySFX/Sorceress_Meteor_Impact_02.wav",
}


def _decode_pcm(raw: bytes, sample_width: int) -> np.ndarray:
    if sample_width == 1:
        return (np.frombuffer(raw, dtype=np.uint8).astype(np.float64) - 128.0) / 128.0
    if sample_width == 2:
        return np.frombuffer(raw, dtype="<i2").astype(np.float64) / 32768.0
    if sample_width == 3:
        packed = np.frombuffer(raw, dtype=np.uint8).reshape(-1, 3)
        values = (
            packed[:, 0].astype(np.int32)
            | (packed[:, 1].astype(np.int32) << 8)
            | (packed[:, 2].astype(np.int32) << 16)
        )
        values = np.where(values & 0x800000, values - 0x1000000, values)
        return values.astype(np.float64) / 8_388_608.0
    if sample_width == 4:
        return np.frombuffer(raw, dtype="<i4").astype(np.float64) / 2_147_483_648.0
    raise ValueError(f"Unsupported PCM width: {sample_width}")


def _resample(signal: np.ndarray, source_rate: int, target_rate: int) -> np.ndarray:
    if source_rate == target_rate or len(signal) < 2:
        return signal.copy()
    size = max(2, round(len(signal) * target_rate / source_rate))
    old_axis = np.linspace(0.0, 1.0, len(signal), endpoint=False)
    new_axis = np.linspace(0.0, 1.0, size, endpoint=False)
    return np.interp(new_axis, old_axis, signal)


def read_wav(path: Path) -> np.ndarray:
    with wave.open(str(path), "rb") as source:
        channels = source.getnchannels()
        rate = source.getframerate()
        data = _decode_pcm(source.readframes(source.getnframes()), source.getsampwidth())
    data = data.reshape(-1, channels).mean(axis=1)
    data = _resample(data, rate, SAMPLE_RATE)
    data -= np.mean(data)
    peak = np.max(np.abs(data)) if len(data) else 0.0
    return data / peak if peak > 1e-9 else data


def seconds(value: float) -> int:
    return max(1, round(value * SAMPLE_RATE))


def canvas(duration: float) -> np.ndarray:
    return np.zeros(seconds(duration), dtype=np.float64)


def place(target: np.ndarray, layer: np.ndarray, at: float = 0.0, gain: float = 1.0) -> None:
    start = max(0, seconds(at))
    if start >= len(target):
        return
    count = min(len(layer), len(target) - start)
    target[start : start + count] += layer[:count] * gain


def fit(signal: np.ndarray, duration: float) -> np.ndarray:
    size = seconds(duration)
    if len(signal) < 2:
        return np.zeros(size)
    old_axis = np.linspace(0.0, 1.0, len(signal), endpoint=False)
    new_axis = np.linspace(0.0, 1.0, size, endpoint=False)
    return np.interp(new_axis, old_axis, signal)


def crop_peak(signal: np.ndarray, duration: float) -> np.ndarray:
    size = min(len(signal), seconds(duration))
    if size >= len(signal):
        return signal.copy()
    squared = signal * signal
    cumulative = np.concatenate(([0.0], np.cumsum(squared)))
    energy = cumulative[size:] - cumulative[:-size]
    start = int(np.argmax(energy))
    return signal[start : start + size].copy()


def spectral_filter(
    signal: np.ndarray,
    low: float = 0.0,
    high: float = SAMPLE_RATE / 2,
    slope: float = 80.0,
) -> np.ndarray:
    if len(signal) < 2:
        return signal.copy()
    spectrum = np.fft.rfft(signal)
    frequencies = np.fft.rfftfreq(len(signal), 1.0 / SAMPLE_RATE)
    response = np.ones_like(frequencies)
    if low > 0.0:
        response *= 1.0 / (1.0 + np.exp(np.clip((low - frequencies) / slope, -60.0, 60.0)))
    if high < SAMPLE_RATE / 2:
        response *= 1.0 / (1.0 + np.exp(np.clip((frequencies - high) / slope, -60.0, 60.0)))
    return np.fft.irfft(spectrum * response, n=len(signal))


def band_noise(duration: float, low: float, high: float) -> np.ndarray:
    signal = RNG.normal(0.0, 1.0, seconds(duration))
    signal = spectral_filter(signal, low, high, max(40.0, low * 0.08))
    peak = np.max(np.abs(signal))
    return signal / peak if peak > 1e-9 else signal


def smoothstep(value: np.ndarray) -> np.ndarray:
    value = np.clip(value, 0.0, 1.0)
    return value * value * (3.0 - 2.0 * value)


def lobe(duration: float, center: float, width: float, attack_power: float = 1.5) -> np.ndarray:
    time = np.arange(seconds(duration)) / SAMPLE_RATE
    before = smoothstep(time / max(center, 0.001)) ** attack_power
    after = np.exp(-np.maximum(0.0, time - center) / max(width, 0.001))
    return np.where(time <= center, before, after)


def fade(signal: np.ndarray, fade_in: float = 0.006, fade_out: float = 0.025) -> np.ndarray:
    result = signal.copy()
    in_count = min(len(result), seconds(fade_in))
    out_count = min(len(result), seconds(fade_out))
    if in_count:
        result[:in_count] *= np.sin(np.linspace(0.0, math.pi / 2.0, in_count)) ** 2
    if out_count:
        result[-out_count:] *= np.cos(np.linspace(0.0, math.pi / 2.0, out_count)) ** 2
    return result


def damped_tone(duration: float, frequency: float, decay: float, phase: float = 0.0) -> np.ndarray:
    time = np.arange(seconds(duration)) / SAMPLE_RATE
    return np.sin(2.0 * math.pi * frequency * time + phase) * np.exp(-time / decay)


def chirp(duration: float, start_hz: float, end_hz: float, decay: float | None = None) -> np.ndarray:
    time = np.arange(seconds(duration)) / SAMPLE_RATE
    slope = (end_hz - start_hz) / max(duration, 1e-6)
    phase = 2.0 * math.pi * (start_hz * time + 0.5 * slope * time * time)
    signal = np.sin(phase)
    if decay is not None:
        signal *= np.exp(-time / decay)
    return signal


def delay_taps(signal: np.ndarray, taps: list[tuple[float, float]]) -> np.ndarray:
    result = signal.copy()
    for delay, gain in taps:
        shifted = np.zeros_like(signal)
        offset = seconds(delay)
        if offset < len(signal):
            shifted[offset:] = signal[:-offset] if offset else signal
        result += shifted * gain
    return result


def master(
    signal: np.ndarray,
    peak: float = 0.9,
    drive: float = 1.18,
) -> np.ndarray:
    signal = spectral_filter(signal - np.mean(signal), 35.0, 18_500.0, 35.0)
    signal = np.tanh(signal * max(0.01, drive))
    signal = fade(signal, 0.004, 0.035)
    current = np.max(np.abs(signal)) if len(signal) else 0.0
    return signal * (peak / current) if current > 1e-9 else signal


def write_wav(path: Path, signal: np.ndarray) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    pcm = np.clip(np.round(signal * 32767.0), -32768, 32767).astype("<i2")
    with wave.open(str(path), "wb") as output:
        output.setnchannels(1)
        output.setsampwidth(2)
        output.setframerate(SAMPLE_RATE)
        output.writeframes(pcm.tobytes())


def make_staff_swing(source: np.ndarray, variant: int) -> np.ndarray:
    duration = 0.42 if variant == 1 else 0.39
    output = canvas(duration)

    # A clean, dry air swing only.  Keep the recorded pass at its original
    # speed, remove blade-like brightness, and add no impact or pitched wood
    # layers; collision receivers own their separate hit sounds.
    air_pass = crop_peak(source, duration)
    air_pass = spectral_filter(
        air_pass,
        145.0 if variant == 1 else 190.0,
        5_600.0 if variant == 1 else 6_200.0,
        145.0,
    )
    place(output, fade(air_pass, 0.004, 0.065), 0.0, 0.94)

    low_air = spectral_filter(air_pass, 65.0, 1_350.0, 80.0)
    place(output, fade(low_air, 0.004, 0.08), 0.0, 0.2)

    # Preserve the retired procedural-air RNG consumption so other generated
    # assets remain byte-identical.
    RNG.normal(0.0, 1.0, seconds(0.46 if variant == 1 else 0.42))
    if variant == 2:
        RNG.normal(0.0, 1.0, seconds(0.24))
    return master(output, 0.86, drive=1.3)


def make_rush(source: np.ndarray, echo_source: np.ndarray) -> np.ndarray:
    duration = 0.44
    output = canvas(duration)

    # Lost Ark Flash Step-style weight distribution: one decisive movement
    # cue followed by two much quieter afterimage passes.  The source remains
    # project-owned dodge audio; this copies no audio from the reference game.
    main_pass = fit(crop_peak(source, 0.39), 0.39)
    main_pass = spectral_filter(main_pass, 105.0, 8_600.0, 145.0)
    place(output, fade(main_pass, 0.004, 0.075), 0.0, 0.9)

    echo = fit(crop_peak(echo_source, 0.15), 0.14)
    echo = spectral_filter(echo, 720.0, 9_800.0, 180.0)
    place(output, fade(echo, 0.003, 0.045), 0.135, 0.25)
    second_echo = fit(crop_peak(source, 0.13), 0.12)
    second_echo = spectral_filter(second_echo, 850.0, 9_400.0, 190.0)
    place(output, fade(second_echo, 0.003, 0.04), 0.245, 0.14)

    body = spectral_filter(main_pass, 48.0, 1_100.0, 75.0)
    place(output, fade(body, 0.003, 0.095), 0.01, 0.24)

    # Preserve the deterministic stream consumed by the retired three-noise
    # version so regenerating RMB cannot alter later bell renders.
    for retired_burst_duration in (0.24, 0.24, 0.31):
        RNG.normal(0.0, 1.0, seconds(retired_burst_duration))
    return master(output, 0.88, drive=1.45)


def electric_crackle(duration: float, density: int, low: float = 1_400.0) -> np.ndarray:
    output = canvas(duration)
    for _ in range(density):
        at = float(RNG.uniform(0.0, max(0.001, duration - 0.025)))
        length = float(RNG.uniform(0.008, 0.035))
        burst = band_noise(length, low, float(RNG.uniform(8_000.0, 16_000.0)))
        burst *= np.exp(-np.arange(len(burst)) / SAMPLE_RATE / max(length * 0.23, 0.002))
        place(output, burst, at, float(RNG.uniform(0.25, 0.9)))
    return output


def crystal_cluster(duration: float, frequencies: list[float], decay: float) -> np.ndarray:
    output = canvas(duration)
    for index, frequency in enumerate(frequencies):
        tone = damped_tone(duration, frequency, decay * (0.82 + index * 0.06), index * 0.63)
        tone += damped_tone(duration, frequency * 1.007, decay * 0.72, index) * 0.38
        output += tone / (1.0 + index * 0.18)
    return output / max(1.0, len(frequencies) * 0.34)


def make_bell_lightning(cast: np.ndarray, hit: np.ndarray) -> np.ndarray:
    duration = 0.76
    output = canvas(duration)
    hit_layer = fit(crop_peak(hit, 0.44), 0.36)
    hit_layer = spectral_filter(hit_layer, 900.0, 15_500.0, 180.0)
    place(output, hit_layer, 0.0, 0.62)

    cast_layer = fit(crop_peak(cast, 0.72), 0.68)
    cast_layer = spectral_filter(cast_layer, 1_100.0, 14_000.0, 220.0)
    place(output, fade(cast_layer, 0.005, 0.12), 0.025, 0.31)
    place(output, electric_crackle(0.48, 34), 0.0, 0.72)

    metal = crystal_cluster(0.72, [936.0, 1_487.0, 2_335.0, 3_910.0], 0.19)
    place(output, metal, 0.008, 0.34)
    tail = delay_taps(output, [(0.041, 0.18), (0.079, 0.1)])
    return master(tail, 0.88)


def make_bell_ice(cast: np.ndarray, freeze: np.ndarray) -> np.ndarray:
    duration = 0.76
    output = canvas(duration)

    # Keep this as a non-tonal frost overlay for the existing physical bell
    # strike.  The former pitched crystal cluster made the hit sound playful.
    freeze_layer = fit(crop_peak(freeze, 0.56), 0.68)
    freeze_layer = spectral_filter(freeze_layer, 260.0, 9_400.0, 155.0)
    place(output, fade(freeze_layer, 0.003, 0.105), 0.0, 0.82)

    cast_layer = fit(crop_peak(cast, 0.43), 0.62)
    cast_layer = spectral_filter(cast_layer, 150.0, 5_200.0, 125.0)
    place(output, fade(cast_layer, 0.004, 0.12), 0.015, 0.32)

    brittle_tail = fit(crop_peak(freeze, 0.3), 0.36)
    brittle_tail = spectral_filter(brittle_tail, 1_450.0, 10_800.0, 190.0)
    place(output, fade(brittle_tail, 0.002, 0.09), 0.075, 0.2)

    # Preserve the old frost-noise RNG consumption so later renders remain
    # byte-identical when this one asset is regenerated.
    RNG.normal(0.0, 1.0, seconds(0.98))
    return master(output, 0.84, drive=3.2)


def make_e_lightning(
    cast: np.ndarray,
    hit: np.ndarray,
    bounce: np.ndarray,
    slam: np.ndarray,
    dark_charge: np.ndarray,
) -> np.ndarray:
    duration = 1.08
    output = canvas(duration)

    # Keep the authored electrical texture intact and slow it slightly.  The
    # previous version used pitched chirps and synthetic crackle bursts, which
    # read as a toy spell instead of a forceful ground sweep.
    cast_layer = fit(crop_peak(cast, 0.84), 0.98)
    cast_layer = spectral_filter(cast_layer, 90.0, 10_500.0, 170.0)
    place(output, fade(cast_layer, 0.004, 0.12), 0.0, 0.54)

    hit_layer = fit(hit, 0.64)
    hit_layer = spectral_filter(hit_layer, 95.0, 9_200.0, 150.0)
    place(output, fade(hit_layer, 0.002, 0.085), 0.055, 0.76)

    bounce_layer = fit(bounce, 0.5)
    bounce_layer = spectral_filter(bounce_layer, 420.0, 8_600.0, 180.0)
    place(output, fade(bounce_layer, 0.002, 0.08), 0.115, 0.32)

    # Dark Knight body layers add impact without introducing a musical pitch.
    slam_layer = fit(crop_peak(slam, 0.78), 0.9)
    slam_layer = spectral_filter(slam_layer, 42.0, 2_900.0, 95.0)
    place(output, fade(slam_layer, 0.003, 0.14), 0.09, 0.46)
    charge_layer = fit(dark_charge, 0.82)
    charge_layer = spectral_filter(charge_layer, 55.0, 5_200.0, 120.0)
    place(output, fade(charge_layer, 0.004, 0.12), 0.02, 0.28)
    return master(output, 0.91)


def make_e_ice(
    cast: np.ndarray,
    freeze: np.ndarray,
    slam: np.ndarray,
    meteor_impact: np.ndarray,
) -> np.ndarray:
    duration = 1.18
    output = canvas(duration)

    # Use only authored frost destruction and physical impact recordings.  No
    # glass-note cluster is added, so the attack stays broad, cold, and heavy.
    cast_layer = fit(crop_peak(cast, 0.9), 1.06)
    cast_layer = spectral_filter(cast_layer, 85.0, 8_200.0, 160.0)
    place(output, fade(cast_layer, 0.005, 0.15), 0.0, 0.46)

    freeze_layer = fit(freeze, 0.94)
    freeze_layer = spectral_filter(freeze_layer, 130.0, 10_500.0, 150.0)
    place(output, fade(freeze_layer, 0.003, 0.13), 0.055, 0.82)

    slam_layer = fit(crop_peak(slam, 0.74), 0.88)
    slam_layer = spectral_filter(slam_layer, 38.0, 2_600.0, 90.0)
    place(output, fade(slam_layer, 0.003, 0.15), 0.16, 0.4)

    impact_layer = fit(meteor_impact, 0.96)
    impact_layer = spectral_filter(impact_layer, 45.0, 4_800.0, 110.0)
    place(output, fade(impact_layer, 0.004, 0.14), 0.19, 0.34)
    return master(output, 0.91, drive=2.35)


def main() -> None:
    sources = {name: read_wav(path) for name, path in SOURCE.items()}
    rendered = {
        "Monk_LMB_StaffSwing_01.wav": make_staff_swing(sources["swing_1"], 1),
        "Monk_LMB_StaffSwing_02.wav": make_staff_swing(sources["swing_2"], 2),
        "Monk_RMB_Rush.wav": make_rush(
            sources["dash"], sources["dash_echo"]
        ),
        "Monk_Bell_Lightning.wav": make_bell_lightning(
            sources["lightning_cast"], sources["lightning_hit"]
        ),
        "Monk_Bell_Ice.wav": make_bell_ice(
            sources["e_ice_cast"], sources["e_ice_freeze"]
        ),
        "Monk_E_Lightning.wav": make_e_lightning(
            sources["e_lightning_cast"],
            sources["e_lightning_hit"],
            sources["e_lightning_bounce"],
            sources["e_slam"],
            sources["e_dark_charge"],
        ),
        "Monk_E_Ice.wav": make_e_ice(
            sources["e_ice_cast"],
            sources["e_ice_freeze"],
            sources["e_slam"],
            sources["e_meteor_impact"],
        ),
    }
    for filename, signal in rendered.items():
        path = OUTPUT_DIR / filename
        write_wav(path, signal)
        rms = math.sqrt(float(np.mean(signal * signal)))
        print(f"{path.relative_to(ROOT)}  {len(signal) / SAMPLE_RATE:.3f}s  peak={np.max(np.abs(signal)):.3f}  rms={rms:.3f}")


if __name__ == "__main__":
    main()

"""Render project HLSL on test patterns and the mail notice texture, independently of the Unity Player."""

import argparse
import json
from pathlib import Path

import moderngl as gl
import numpy as np
from hlsl_quad import draw, program
from PIL import Image

ROOT = Path(__file__).resolve().parents[2]


def mail_texture():
    with Image.open(ROOT / "Assets/1_Core/Resources/MailNoticeScreen.png") as texture:
        rgba = np.asarray(texture.convert("RGBA"), dtype=np.float32)[::-1] / 255
    rgb = rgba[:, :, :3]
    rgba[:, :, :3] = np.where(
        rgb <= 0.04045, rgb / 12.92, ((rgb + 0.055) / 1.055) ** 2.4
    )
    return rgba


def measure_scanlines(ctx, crt, strength, opacity):
    # Projected panel size, not window size. At most half a cycle per pixel
    # can be represented. At and above that limit only the mean should remain.
    measurements = []
    for height in (240, 320, 360, 400, 480, 540, 640, 720, 900, 1080):
        white = np.ones((height, 32, 4), np.float32)
        rows = draw(ctx, crt, white, signal=(strength, opacity, 320, 0))[
            :, 0, 1
        ].astype(float)
        spectrum = abs(np.fft.rfft(rows - rows.mean()))
        spread = float(np.ptp(rows))
        peak = int(spectrum.argmax()) if spread > 1e-4 else 0
        expected_lines = 0 if height <= 640 else 320
        measurements.append(
            {
                "height": height,
                "mean": float(rows.mean()),
                "range": spread,
                "cycles": peak,
                "passed": bool(
                    abs(rows.mean() - (1 - 0.5 * strength * opacity)) < 1e-4
                    and peak == expected_lines
                    and (not expected_lines or spread > 0.05 * strength * opacity)
                ),
            }
        )
    return measurements


def probe(ctx, shaders, output):
    crt_path = shaders / "CrtDisplay.shader"
    crt = program(crt_path)
    clipped = program(
        crt_path, "#define UNITY_UI_CLIP_RECT 1\n#define UNITY_UI_ALPHACLIP 1\n"
    )
    room = program(shaders / "RoomAtmosphere.shader")
    h, w = 640, 1024
    y, x = np.mgrid[:h, :w]
    pattern = np.ones((h, w, 4), np.float32)
    pattern[:, :, :3] = np.array([0.08, 0.26, 0.15]) * (0.25 + 0.75 * x / w)[:, :, None]
    pattern[(x % 64 < 1) | (y % 64 < 1)] = [0.18, 0.42, 0.22, 1]
    radius = np.hypot(y - h / 2, x - w / 2)
    for r in (92, 182, 272):
        pattern[np.abs(radius - r) < 1.5] = [0.38, 0.86, 0.54, 1]
    baseline = draw(ctx, crt, pattern)
    neutral = draw(ctx, crt, pattern, reveal=(0, 0, 0, 0))
    opening = draw(ctx, crt, pattern, reveal=(0.5, 1, 1, 0))
    sweep = draw(ctx, crt, pattern, reveal=(1, 0.5, 1, 0))
    mask = draw(ctx, clipped, pattern)
    noise = draw(ctx, crt, pattern, signal=(0.55, 0, 320, 0.02), time=0.3)
    dust = draw(ctx, room, pattern, room=True)
    sprite = mail_texture()
    mail = draw(ctx, crt, sprite, signal=(0.55, 0.07, 320, 0))
    still = draw(ctx, crt, sprite, signal=(0.55, 0.07, 320, 0), time=1)
    enlarged = draw(
        ctx, crt, sprite, signal=(0.55, 0.2, 320, 0), target_size=(768, 480)
    )
    moving = draw(ctx, crt, pattern, signal=(0.55, 0, 320, 0.02), time=0.4)
    falloff = (
        np.maximum(0, 1 - ((x + 0.5) / w * 2 - 1) ** 2 - ((y + 0.5) / h * 2 - 1) ** 2)
        ** 2
    )
    for name, image in (
        ("input", baseline),
        ("opening", opening),
        ("sweep", sweep),
        ("mask", mask),
        ("noise", noise),
        ("dust", dust),
        ("mail", mail),
        ("mail-480", enlarged),
    ):
        rgb = np.clip(image[:, :, :3] * image[:, :, 3:4], 0, 1)
        rgb = np.where(rgb <= 0.0031308, 12.92 * rgb, 1.055 * rgb ** (1 / 2.4) - 0.055)
        Image.fromarray(np.rint(rgb[::-1] * 255).astype("uint8")).save(
            output / f"{name}.png"
        )
    delta = abs(sweep - baseline).max(axis=2)
    checks = {
        # A uniformly coloured strip at the edge of the actual envelope sprite.
        "mail_edge": np.ptp(enlarged[20:-20, 20, 1]) < 1e-5,
        "stationary_mail": np.array_equal(mail, still),
        "mail_brightness": np.allclose(
            mail[:, :, :3], sprite[:, :, :3] * (1 - 0.55 * 0.07 * 0.5), atol=2e-5
        ),
        "grain_changes": np.max(abs(moving - noise)) > 1e-4,
        "identity": np.max(abs(pattern - baseline)) < 1e-6,
        "motion_off": np.max(abs(neutral - baseline)) < 1e-6,
        "clip": np.array_equal(
            mask[:, :, 3],
            (abs(x + 0.5 - w / 2) < w / 4) & (abs(y + 0.5 - h / 2) < h / 4),
        ),
        "opening": opening[:80, :, :3].max() == 0
        and np.allclose(opening[h // 2], baseline[h // 2]),
        "sweep": 0 < (delta > 1e-5).sum() < w * h // 3,
        "noise": np.max(abs(noise - baseline)) > 1e-4
        and np.allclose(noise[:, :, 3], baseline[:, :, 3]),
        "dust": np.max(abs(dust[:, :, 3] - falloff)) < 1e-5,
    }
    # TerminalPanel prefab defaults, maximum player slider, then full signal for stress.
    scans = {
        name: measure_scanlines(ctx, crt, strength, opacity)
        for name, strength, opacity in (
            ("default", 0.55, 0.07),
            ("slider_max", 0.55, 0.2),
            ("stress", 1, 0.2),
        )
    }
    return {
        "renderer": ctx.info["GL_RENDERER"],
        "version": ctx.info["GL_VERSION"],
        "checks": {key: bool(value) for key, value in checks.items()},
        "scanlines": scans,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--shaders", type=Path, default=ROOT / "Assets/1_Core/Resources"
    )
    parser.add_argument(
        "--out", type=Path, default=ROOT / "Builds/VisualChecks/shaders"
    )
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    ctx = gl.create_standalone_context(backend="egl", require=450)
    if "GL_ARB_gl_spirv" not in ctx.extensions:
        raise SystemExit("The EGL driver must support GL_ARB_gl_spirv")
    try:
        result = probe(ctx, args.shaders, args.out)
    finally:
        ctx.release()
    (args.out / "results.json").write_text(
        json.dumps(result, indent=2, allow_nan=False) + "\n"
    )
    failed = [key for key, value in result["checks"].items() if not value]
    for name, measurements in result["scanlines"].items():
        failed.extend(
            f"{name}/{m['height']}px" for m in measurements if not m["passed"]
        )
    print(result["renderer"], args.out / "results.json")
    if failed:
        raise SystemExit("Failed: " + ", ".join(failed))
    print("Passed all shader and scanline checks")


if __name__ == "__main__":
    main()

"""Build or run a Codetective visual-check Player on Linux and verify the resulting frames."""

import argparse
import json
import os
import re
import shutil
import signal
import subprocess
import tempfile
from datetime import datetime
from pathlib import Path

import numpy as np
from PIL import Image, ImageChops, ImageStat

ROOT = Path(__file__).resolve().parents[2]
SIZE = (1280, 720)
STAGES = (
    "title",
    "slots",
    "room",
    "paper",
    "rotated",
    "notice",
    "mail",
    "incoming",
    "oath",
    "command",
    "ended",
    "visitor",
    "choices",
    "consultation",
    "reply",
    "mission",
    "case",
    "reporter",
)
SHOTS = [f"{i:02}-{stage}.png" for i, stage in enumerate(STAGES, 1)]
# Compare static screens with a reviewed run. The visitor and dialogue vary by design.
REFERENCE = ("01-title.png", "02-slots.png", "07-mail.png")
ERRORS = re.compile(
    r"Shader error in|Shader .* is not supported|Failed to create graphics device|"
    r"\b\w+Exception:|Visual check failed at |Compilation failed:",
    re.IGNORECASE,
)


def run(cmd, env, log, timeout):
    print(f"Running {cmd[0]} (log {log})", flush=True)
    with subprocess.Popen(cmd, env=env, start_new_session=True) as proc:
        try:
            code = proc.wait(timeout=timeout)
        except (subprocess.TimeoutExpired, KeyboardInterrupt):
            # Also stop Xvfb or a Player child when the launcher times out.
            os.killpg(proc.pid, signal.SIGKILL)
            raise
    if code:
        raise RuntimeError(f"Exit {code}, see {log}")
    check_log(log)


def check_log(path):
    with path.open(errors="replace") as stream:
        for line in stream:
            if ERRORS.search(line):
                raise RuntimeError(f"{path}: {line.strip()}")


def build(unity, output):
    player = output / "build/Codetective.x86_64"
    player.parent.mkdir()
    log = output / "build.log"
    cmd = [
        unity,
        "-batchmode",
        "-nographics",
        "-quit",
        "-projectPath",
        ROOT,
        "-buildTarget",
        "StandaloneLinux64",
        "-executeMethod",
        "Codetective.VisualChecks.VisualCheckBuild.BuildLinux",
        "-logFile",
        log,
    ]
    run(cmd, dict(os.environ, CODETECTIVE_BUILD_PATH=str(player)), log, 3600)
    return player


def player_env(home, output):
    # Leave the builder's Unity installation and licensing environment alone.
    env = dict(os.environ)
    if env.get("DISPLAY"):
        env.setdefault("XAUTHORITY", str(Path.home() / ".Xauthority"))
    for name, subdir in (
        ("XDG_CONFIG_HOME", "config"),
        ("XDG_DATA_HOME", "data"),
        ("XDG_CACHE_HOME", "cache"),
    ):
        folder = home / subdir
        folder.mkdir()
        env[name] = str(folder)
    env.update(
        HOME=str(home),
        CODETECTIVE_VISUAL_HOME=str(home),
        CODETECTIVE_VISUAL_OUT=str(output),
    )
    return env


def play(player, output, software):
    if not player.is_file() or not os.access(player, os.X_OK):
        raise ValueError(f"Expected an executable visual-check Player at {player}")
    log = output / "player.log"
    # A graphical Player needs a real end-of-frame even on CI. Never use -nographics here.
    cmd = [
        player,
        "-screen-fullscreen",
        "0",
        "-screen-width",
        str(SIZE[0]),
        "-screen-height",
        str(SIZE[1]),
        "-logFile",
        log,
    ]
    with tempfile.TemporaryDirectory(prefix="codetective-visual-") as tmp:
        env = player_env(Path(tmp).resolve(), output)
        if software:
            cmd.append("-force-glcore")
            env["LIBGL_ALWAYS_SOFTWARE"] = "1"
        if not env.get("DISPLAY"):
            if not shutil.which("xvfb-run"):
                raise RuntimeError(
                    "No DISPLAY. Install xvfb and xauth to run a graphical Player."
                )
            cmd = ["xvfb-run", "-a", "-s", "-screen 0 1600x900x24", *cmd]
        run(cmd, env, log, 420)


def read_frame(path):
    with Image.open(path) as image:
        if image.format != "PNG" or image.size != SIZE:
            raise ValueError(f"Unexpected frame size or format at {path}")
        return image.convert("RGB")


def verify(folder, baseline=None):
    device = (folder / "complete.txt").read_text().strip()
    if not device or " / Null / " in device:
        raise ValueError("Missing graphics device")
    check_log(folder / "player.log")
    frames = {}
    problems = []
    previous = None
    for name in SHOTS:
        frame = read_frame(folder / name)
        r, g, b = np.asarray(frame).transpose(2, 0, 1)
        pink = float(((r > 225) & (g < 35) & (b > 225)).mean())
        contrast = ImageStat.Stat(frame.convert("L")).stddev[0]
        frames[name] = {"magenta_fraction": pink, "luma_stddev": contrast}
        if pink > 0.001 or contrast < 3:
            problems.append(f"{name} looks blank or has error pixels")
        if previous and ImageChops.difference(frame, previous).getbbox() is None:
            problems.append(f"{name} is identical to the previous frame")
        if baseline and name in REFERENCE:
            reference = read_frame(baseline / name)
            delta = ImageChops.difference(frame, reference)
            error = sum(ImageStat.Stat(delta).mean) / 3
            frames[name]["baseline_mae"] = error
            if error > 4:
                delta.point(lambda x: min(255, 4 * x)).save(folder / ("diff-" + name))
                problems.append(
                    f"{name} mean RGB difference {error:.2f} exceeds 4 / 255"
                )
        previous = frame
    (folder / "comparison.json").write_text(
        json.dumps({"device": device, "frames": frames, "problems": problems}, indent=2)
        + "\n"
    )
    if problems:
        raise ValueError("\n".join(problems))
    print(f"Verified {len(frames)} frames on {device} in {folder}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument(
        "--unity", type=Path, help="Unity editor executable with Linux Build Support"
    )
    source.add_argument(
        "--player", type=Path, help="Player built with VisualCheckBuild.BuildLinux"
    )
    source.add_argument(
        "--verify", type=Path, help="Check an existing run without starting a process"
    )
    parser.add_argument(
        "--software",
        action="store_true",
        help="Use Mesa software rendering and OpenGL Core",
    )
    parser.add_argument(
        "--baseline", type=Path, help="Previously reviewed run directory"
    )
    parser.add_argument("--out", type=Path, help="New directory for this run")
    args = parser.parse_args()
    if args.verify:
        if args.out or args.software:
            parser.error("--verify only accepts --baseline")
        output = args.verify.resolve()
    else:
        output = (
            args.out
            or ROOT / "Builds/VisualChecks" / datetime.now().strftime("%Y%m%d-%H%M%S")
        ).resolve()
        output.mkdir(parents=True, exist_ok=False)
        player = (
            build(args.unity.resolve(), output) if args.unity else args.player.resolve()
        )
        play(player, output, args.software)
    if args.baseline and args.baseline.resolve() == output:
        parser.error("Select a separate baseline directory")
    verify(output, args.baseline)


if __name__ == "__main__":
    try:
        main()
    except (OSError, RuntimeError, ValueError, subprocess.TimeoutExpired) as error:
        raise SystemExit(str(error)) from error

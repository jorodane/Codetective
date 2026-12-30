"""Test the capture verifier with synthetic frames. No Player or graphics API required."""

import json
import os
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import run_player as runner
from PIL import Image, ImageDraw


class CaptureTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.path = Path(temp.name)
        self.size = (200, 120)
        resize = patch.object(runner, "SIZE", self.size)
        resize.start()
        self.addCleanup(resize.stop)
        (self.path / "complete.txt").write_text("test / fixture / test")
        (self.path / "player.log").write_text("End")
        for index, name in enumerate(runner.SHOTS):
            image = Image.new("RGB", self.size, "#101912")
            ImageDraw.Draw(image).rectangle((0, 0, 20 + index, 40), fill="#64d49a")
            image.save(self.path / name)

    def test_complete(self):
        runner.verify(self.path)
        result = json.loads((self.path / "comparison.json").read_text())
        self.assertEqual(len(result["frames"]), 18)
        self.assertEqual(result["problems"], [])

    def test_unfinished_run(self):
        (self.path / "complete.txt").unlink()
        with self.assertRaises(FileNotFoundError):
            runner.verify(self.path)

    def test_missing_capture(self):
        (self.path / runner.SHOTS[4]).unlink()
        with self.assertRaises(FileNotFoundError):
            runner.verify(self.path)

    def test_unchanged(self):
        (self.path / runner.SHOTS[2]).write_bytes(
            (self.path / runner.SHOTS[1]).read_bytes()
        )
        with self.assertRaisesRegex(ValueError, "identical"):
            runner.verify(self.path)

    def test_rendering_errors(self):
        frame = self.path / runner.SHOTS[2]
        Image.new("RGB", self.size, "black").save(frame)
        with self.assertRaisesRegex(ValueError, "blank"):
            runner.verify(self.path)
        image = Image.open(self.path / runner.SHOTS[0])
        image.paste("magenta", (10, 10, 100, 100))
        image.save(frame)
        with self.assertRaisesRegex(ValueError, "error pixels"):
            runner.verify(self.path)
        Image.new("RGB", (14, 20)).save(frame)
        with self.assertRaisesRegex(ValueError, "size"):
            runner.verify(self.path)

    def test_logged_error_even_after_last_capture(self):
        for fault in ("NullReferenceException: error", "Shader error in 'UI/CRT'"):
            (self.path / "player.log").write_text(fault)
            with self.assertRaisesRegex(RuntimeError, "player.log"):
                runner.verify(self.path)

    def test_reference_difference_preserves_original(self):
        reference = self.path / "reference"
        reference.mkdir()
        for name in runner.REFERENCE:
            (reference / name).write_bytes((self.path / name).read_bytes())
        runner.verify(self.path, reference)
        name = runner.REFERENCE[-1]
        original = (reference / name).read_bytes()
        Image.new("RGB", self.size, "#ffcc00").save(self.path / name)
        with self.assertRaisesRegex(ValueError, "mean RGB difference"):
            runner.verify(self.path, reference)
        self.assertTrue((self.path / ("diff-" + name)).exists())
        self.assertEqual((reference / name).read_bytes(), original)

    def test_player_saves_are_isolated(self):
        original = os.environ.copy()
        env = runner.player_env(self.path, self.path / "results")
        self.assertEqual(os.environ.copy(), original)
        for key in ("HOME", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_CACHE_HOME"):
            self.assertTrue(Path(env[key]).is_relative_to(self.path))
        self.assertEqual(env["CODETECTIVE_VISUAL_HOME"], env["HOME"])

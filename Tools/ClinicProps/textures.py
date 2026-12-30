"""Original, periodic surface and tangent-normal textures, rendered with Blender."""

from pathlib import Path

import bpy
import numpy as np

OUT = Path(__file__).resolve().parents[2] / "Assets/1_Core/Art/ClinicProps/Textures"
size = 512
rng = np.random.default_rng(203)
y, x = np.mgrid[:size, :size] * 2 * np.pi / size


def field(frequency):
    noise = rng.standard_normal(x.shape)
    k = np.fft.fftfreq(size) * size / frequency
    z = np.fft.ifft2(np.fft.fft2(noise) * np.exp(-(k[None, :] ** 2) - k[:, None] ** 2)).real
    return z / z.std()


def output(name, rgb):
    image = bpy.data.images.new(name, width=size, height=size, alpha=False, float_buffer=False)
    image.colorspace_settings.name = "Non-Color"
    rgba = np.ones((size, size, 4), np.float32)
    rgba[:, :, :3] = np.clip(rgb, 0, 1)
    image.pixels.foreach_set(rgba.ravel())
    image.file_format = "PNG"
    image.filepath_raw = str(OUT / (name + ".png"))
    image.save()
    bpy.data.images.remove(image)


def material(name, h, col, depth):
    u, v = [(np.roll(h, 1, i) - np.roll(h, -1, i)) * depth for i in (1, 0)]
    n = np.stack((u, v, np.ones(x.shape)), axis=-1)
    output(name + "N", n / np.linalg.norm(n, axis=-1, keepdims=True) * 0.5 + 0.5)
    output(name, col[:, :, None])


fine, soft, broad = field(285), field(90), field(7)
material("Glaze", soft, 0.988 + 0.008 * broad + 0.01 * fine - 0.29 * np.maximum(0, soft - 2.8), 0.038)
material("Mould", soft + 0.35 * fine, 0.95 + 0.031 * soft + 0.014 * fine + 0.008 * broad, 0.155)
brushed = field(165) * 0.2 + np.tile(rng.normal(size=(size, 1)), (1, size))
material("Brush", brushed, 0.914 + 0.048 * brushed + 0.014 * soft, 0.107)
twill = np.sin(48 * x + 1.3 * np.sin(24 * y)) * np.sin(48 * y + 1.3 * np.sin(24 * x))
thread = np.cos(96 * y) * 0.25 + np.cos(96 * x) * 0.25
weave = twill + thread + 0.09 * fine
material("Weave", weave, 0.88 + 0.13 * weave + 0.012 * broad, 0.41)
wood = np.sin(15 * y + 2 * np.sin(x) + 0.44 * field(4)) + np.cos(49 * y + 1.7 * field(4)) * 0.31
material("Grain", wood + brushed * 0.23, 0.86 + 0.10 * wood + 0.023 * brushed, 0.16)

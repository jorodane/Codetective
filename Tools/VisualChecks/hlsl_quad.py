"""Linux fixture for single-pass Codetective shaders on a clip-space quad."""

import atexit
import ctypes as ct
import re

import moderngl as gl
import numpy as np

C = ct.CDLL("libshaderc.so.1")
G = ct.CDLL("libGL.so.1")
p = ct.c_void_p
s = ct.c_char_p
u = ct.c_uint
n = ct.c_size_t
i = ct.c_int
b = ct.c_bool


def fn(lib, name, ret, *args):
    f = getattr(lib, name)
    f.restype = ret
    f.argtypes = args
    return f


def compiler(name, ret, *args):
    return fn(C, "shaderc_" + name, ret, *args)


# shaderc_source_language_hlsl = 1, shaderc_vertex_shader = 0, shaderc_fragment_shader = 1.
cc = compiler("compiler_initialize", p)()
opts = compiler("compile_options_initialize", p)()
if not cc or not opts:
    raise RuntimeError("Could not initialize libshaderc")
atexit.register(compiler("compiler_release", None, p), cc)
atexit.register(compiler("compile_options_release", None, p), opts)
compiler("compile_options_set_source_language", None, p, i)(opts, 1)
for opt in ["auto_map_locations", "auto_combined_image_sampler", "auto_bind_uniforms"]:
    compiler("compile_options_set_" + opt, None, p, b)(opts, True)


def compile_hlsl(name, source, stage):
    src = source.encode()
    res = compiler("compile_into_spv", p, p, s, n, i, s, s, p)(
        cc, src, len(src), stage, name.encode(), b"main", opts
    )
    if not res:
        raise RuntimeError("shaderc allocation failed")
    try:
        err = compiler("result_get_error_message", s, p)(res)
        if err:
            print(err.decode())
        if compiler("result_get_compilation_status", i, p)(res):
            raise RuntimeError(name)
        return ct.string_at(
            compiler("result_get_bytes", p, p)(res),
            compiler("result_get_length", n, p)(res),
        )
    finally:
        compiler("result_release", None, p)(res)


# A planar clip-space fixture. Host-only definitions for Unity-provided includes.
adapter = """
#define fixed4 float4
#define UNITY_VERTEX_INPUT_INSTANCE_ID
#define UNITY_VERTEX_OUTPUT_STEREO
#define UNITY_SETUP_INSTANCE_ID(x)
#define UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(x)
#define TRANSFORM_TEX(coord, tex) ((coord) * _MainTex_ST.xy + _MainTex_ST.zw)
#define tex2Dgrad(tex,uv,x,y) tex.SampleGrad(sam, uv, x, y)
static const float4x4 identity4 = float4x4(1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1);
#define UNITY_MATRIX_VP identity4
#define unity_ObjectToWorld identity4
#define unity_WorldToObject identity4
float4 TransformObjectToHClip(float3 v) { return float4(v,1); }
float3 SRGBToLinear(float3 v) {return v<=0.04045 ? v/12.92 : pow((v+0.055)/1.055,2.4);}
float3 GammaToLinearSpace(float3 v){return SRGBToLinear(v);}
float3 LinearToGammaSpace(float3 v){return v<=0.0031308 ? v*12.92 : 1.055*pow(max(0,v),1.0/2.4)-0.055;}
float UnityGet2DClipping(float2 p, float4 r){ return all(p>=r.xy) && all(p<=r.zw) ? 1 : 0; }
"""


def modules(path, defines=""):
    text = path.read_text(encoding="utf8")
    name = path.name
    src = re.search(r"(?:CG|HLSL)PROGRAM(.*?)(?:ENDCG|ENDHLSL)", text, re.DOTALL)[1]
    stages = re.findall(r"#pragma (?:vertex|fragment) (\w+)", src)
    src = re.sub(r"(?m)^\s*#(?:include|pragma) .*$", "", src)
    # Expose the legacy texture sampler and global uniforms to shaderc.
    src = src.replace(
        "sampler2D _MainTex;",
        "Texture2D _MainTex : register(t0); SamplerState sam : register(s0);\ncbuffer Signal : register(b0) {",
    ).replace("float _CrtTime;", "float _CrtTime; };")
    if len(stages) != 2:
        raise ValueError(f"{name} must have one vertex and fragment entry point")
    return [
        compile_hlsl(
            name, defines + adapter + re.sub(r"\b" + entry + r"\(", "main(", src), stage
        )
        for stage, entry in enumerate(stages)
    ]


def glcall(name, ret, *args):
    return fn(G, "gl" + name, ret, *args)


def check(kind, obj):
    ok = i(0)
    flag = 0x8B81 if kind == "Shader" else 0x8B82
    glcall("Get" + kind + "iv", None, u, u, p)(obj, flag, ct.byref(ok))
    if ok.value:
        return
    msg = ct.create_string_buffer(2048)
    glcall("Get" + kind + "InfoLog", None, u, i, p, p)(obj, 2048, None, msg)
    raise RuntimeError((kind, msg.value, hex(glcall("GetError", u)())))


# Load the SPIR-V binaries directly. Use explicit locations because drivers
# can return empty names when reflecting shader inputs from SPIR-V.
def program(path, defines=""):
    mods = modules(path, defines)
    program_id = glcall("CreateProgram", u)()
    for bits, which in zip(mods, [0x8B31, 0x8B30]):
        obj = u(glcall("CreateShader", u, u)(which))
        glcall("ShaderBinary", None, i, p, u, p, i)(
            1, ct.byref(obj), 0x9551, bits, len(bits)
        )
        glcall("SpecializeShaderARB", None, u, s, u, p, p)(obj, b"main", 0, None, None)
        check("Shader", obj)
        glcall("AttachShader", None, u, u)(program_id, obj)
        glcall("DeleteShader", None, u)(obj)
    glcall("LinkProgram", None, u)(program_id)
    check("Program", program_id)
    return program_id


def draw(
    ctx,
    prog,
    pattern,
    *,
    room=False,
    target_size=None,
    reveal=(1, 1, 1, 0),
    signal=(0, 0, 320, 0),
    time=0,
    mask=(-0.5, -0.5, 0.5, 0.5),
    grid=(0, 0, 0, 0),
):
    source_size = pattern.shape[1::-1]
    W, H = target_size or source_size
    tex = ctx.texture(source_size, 4, pattern.tobytes(), dtype="f4")
    tex.filter = (gl.LINEAR, gl.LINEAR) if target_size else (gl.NEAREST, gl.NEAREST)
    tex.use(0)
    out = ctx.texture((W, H), 4, dtype="f4")
    fbo = ctx.framebuffer([out])
    ubo = ctx.buffer(reserve=256)
    ubo.bind_to_uniform_block(0)
    vtx = []
    for a, d in [(0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1)]:
        vtx.extend(
            [
                a * 2 - 1,
                d * 2 - 1,
                0,
                1,
                1,
                1,
                1,
                1,
                2 * a - 1 if room else a,
                2 * d - 1 if room else d,
                a,
                d,
            ]
        )

    vb = ctx.buffer(np.array(vtx, np.float32).tobytes())
    vao = u(0)
    glcall("GenVertexArrays", None, i, p)(1, ct.byref(vao))
    glcall("BindVertexArray", None, u)(vao)
    glcall("BindBuffer", None, u, u)(0x8892, vb.glo)
    for index, size, start in [(0, 4, 0), (1, 4, 4), (2, 2, 8), (3, 2, 10)]:
        glcall("EnableVertexAttribArray", None, u)(index)
        glcall("VertexAttribPointer", None, u, i, u, b, i, p)(
            index, size, 0x1406, False, 48, p(4 * start)
        )
    # Match the order of float4 globals in CrtDisplay.shader, ending in _CrtTime.
    data = [
        (1, 1, 1, 1),
        (0, 0, 0, 0),
        (1, 1, 0, 0),
        mask,
        signal,
        (0.008, 0, 0, 0),
        (0, 0, 0, 0),
        grid,
        reveal,
        (time, 0, 0, 0),
    ]
    ubo.write(np.asarray(data, np.float32).tobytes())
    fbo.use()
    fbo.clear(0, 0, 0, 0)
    ctx.disable(gl.BLEND | gl.DEPTH_TEST | gl.CULL_FACE)
    glcall("UseProgram", None, u)(prog)
    glcall("DrawArrays", None, u, i, i)(4, 0, len(vtx) // 12)
    frame = np.frombuffer(fbo.read(components=4, dtype="f4"), dtype=np.float32).reshape(
        H, W, 4
    )
    glcall("DeleteVertexArrays", None, i, p)(1, ct.byref(vao))
    vb.release()
    err = glcall("GetError", u)()
    fbo.release()
    out.release()
    tex.release()
    ubo.release()
    if err:
        raise RuntimeError(f"OpenGL draw failed: {err:#x}")
    return frame

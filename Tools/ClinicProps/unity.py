"""Unity sidecars. Map FBX material slots to shared URP assets by their stable Blender names."""

from uuid import NAMESPACE_URL, uuid5

from geometry import BASE, MODELS, TEXTURES
from surfaces import PALETTE

MATERIALS = TEXTURES.parent / "Materials"


def uid(path):
    return uuid5(NAMESPACE_URL, "codetective/clinic/" + path.relative_to(BASE).as_posix()).hex


def sidecar(path, body):
    meta = path.with_name(path.name + ".meta")
    meta.write_text("fileFormatVersion: 2\nguid: " + uid(path) + "\n" + body)


def texture(file):
    return (
        "{fileID: 2800000, guid: " + uid(TEXTURES / (file + ".png")) + ", type: 3}" if file else "{fileID: 0}"
    )


def material(name, spec):
    path = MATERIALS / (name + ".mat")
    color, smooth, metal, base = spec[:4]
    normal, strength = spec[4:] if len(spec) > 4 else (None, 1)
    clear = name == "Vinyl"
    keywords = (["  - _NORMALMAP"] if normal else []) + (["  - _SURFACE_TYPE_TRANSPARENT"] if clear else [])
    rgb = [round(int(color[i : i + 2], 16) / 255, 6) for i in (0, 2, 4)]
    rgba = "{r: %s, g: %s, b: %s, a: %s}" % (*rgb, 0.23 if clear else 1)
    floats = dict(
        _AlphaClip=0,
        _Blend=0,
        _BlendModePreserveSpecular=0,
        _BumpScale=strength,
        _Cull=2,
        _Cutoff=0.5,
        _DstBlend=10 if clear else 0,
        _DstBlendAlpha=10 if clear else 0,
        _EnvironmentReflections=1,
        _Metallic=metal,
        _OcclusionStrength=1,
        _ReceiveShadows=1,
        _Smoothness=smooth,
        _SpecularHighlights=1,
        _SrcBlend=5 if clear else 1,
        _SrcBlendAlpha=1,
        _Surface=int(clear),
        _WorkflowMode=1,
        _ZWrite=int(not clear),
    )
    lines = f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!21 &2100000
Material:
  serializedVersion: 8
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {name}
  m_Shader: {{fileID: 4800000, guid: 933532a4fcc9baf4fa0491de14d08ed7, type: 3}}
  m_Parent: {{fileID: 0}}
  m_ModifiedSerializedProperties: 0
  m_ValidKeywords:{chr(10) + chr(10).join(keywords) if keywords else " []"}
  m_InvalidKeywords: []
  m_LightmapFlags: 4
  m_EnableInstancingVariants: 1
  m_DoubleSidedGI: 0
  m_CustomRenderQueue: {3000 if clear else -1}
  stringTagMap:
    RenderType: {"Transparent" if clear else "Opaque"}
  disabledShaderPasses: {"[ShadowCaster, DepthOnly]" if clear else "[]"}
  m_SavedProperties:
    serializedVersion: 3
    m_TexEnvs:
"""
    for key, file in [("_BaseMap", base), ("_BumpMap", normal), ("_MainTex", base)]:
        lines += f"    - {key}:\n        m_Texture: {texture(file)}\n        m_Scale: {{x: 1, y: 1}}\n        m_Offset: {{x: 0, y: 0}}\n"
    lines += "    m_Ints: []\n    m_Floats:\n" + "".join(f"    - {k}: {v}\n" for k, v in floats.items())
    lines += f"    m_Colors:\n    - _BaseColor: {rgba}\n    - _Color: {rgba}\n    - _EmissionColor: {{r: 0, g: 0, b: 0, a: 1}}\n  m_BuildTextureStacks: []\n"
    path.write_text(lines)
    sidecar(path, "NativeFormatImporter:\n  externalObjects: {}\n  mainObjectFileID: 2100000\n")


def setup():
    for path in (BASE / "Art", TEXTURES.parent, TEXTURES, MATERIALS, MODELS):
        path.mkdir(exist_ok=True)
        if not path.with_suffix(".meta").exists():
            sidecar(path, "folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n")
    for path in TEXTURES.glob("*.png"):
        normal = path.stem.endswith("N")
        size = {"Coffee": 1024, "Newsprint": 1024, "Daily": 2048}.get(path.stem, 512)
        sidecar(
            path,
            f"""TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 1
    sRGBTexture: {int(not normal)}
  bumpmap:
    convertToNormalMap: 0
    externalNormalMap: 0
    flipGreenChannel: 0
  isReadable: 0
  maxTextureSize: {size}
  textureSettings:
    serializedVersion: 2
    filterMode: 2
    aniso: 4
    mipBias: 0
    wrapU: 0
    wrapV: 0
    wrapW: 0
  nPOTScale: 0
  alphaUsage: 0
  alphaIsTransparency: 0
  textureType: {int(normal)}
  textureShape: 1
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: {size}
    textureFormat: -1
    textureCompression: 1
    compressionQuality: 70
    overridden: 0
""",
        )
    for name, spec in PALETTE.items():
        material(name, spec)


def importer(path, names):
    slots = "".join(
        f"""  - first:
      type: UnityEngine:Material
      assembly: UnityEngine.CoreModule
      name: {name}
    second: {{fileID: 2100000, guid: {uid(MATERIALS / (name + ".mat"))}, type: 2}}
"""
        for name in sorted(names)
    )
    sidecar(
        path,
        "ModelImporter:\n  serializedVersion: 21300\n  internalIDToNameTable: []\n  externalObjects:\n"
        + slots
        + """  materials:
    materialImportMode: 2
    materialName: 0
    materialSearch: 1
    materialLocation: 1
  animations:
    optimizeGameObjects: 0
    isReadable: 0
  meshes:
    globalScale: 1
    meshCompression: 0
    addColliders: 0
    useSRGBMaterialColor: 1
    sortHierarchyByName: 1
    importVisibility: 1
    importBlendShapes: 0
    importCameras: 0
    importLights: 0
    fileIdsGeneration: 2
    useFileUnits: 1
    weldVertices: 1
    bakeAxisConversion: 0
    preserveHierarchy: 1
    meshOptimizationFlags: -1
    indexFormat: 0
    useFileScale: 1
  tangentSpace:
    normalSmoothAngle: 60
    normalImportMode: 0
    tangentImportMode: 3
    normalCalculationMode: 4
  importAnimation: 0
  animationType: 0
  avatarSetup: 0
""",
    )

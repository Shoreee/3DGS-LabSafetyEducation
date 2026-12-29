"""Run before opening Unity. Use the PICO Integration SDK 3.4.0 package directory."""
from pathlib import Path
from shutil import copyfile
import argparse

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("package", type=Path)
package = parser.parse_args().package
dest = Path(__file__).resolve().parents[1] / "Assets/Resources/PicoGrip"
src = package / "Assets/Resources/Controller"
files = {
    "FourMap.png": "PICO 4/Textures/PICO4_Controller_Albedo.png",
    "UltraMap.png": "PICO 4U/Textures/o_com_sparrow_01_b.png",
}
for side in ("Left", "Right"):
    files[f"Four{side}.fbx"] = f"PICO 4/Meshes/PICO4_Controller_{side}.fbx"
    files[f"Ultra{side}.fbx"] = f"PICO 4U/Animation/mesh/o_com_PICO4U_{side.lower()}_01.fbx"
for name, source in files.items():
    if not (src / source).is_file():
        parser.error(f"Missing SDK asset: {src / source}")
    if (dest / name).exists() and (dest / name).read_bytes() != (src / source).read_bytes():
        parser.error(f"Refusing to overwrite modified asset: {name}")
for name, source in files.items():
    copyfile(src / source, dest / name)
if (package / "LICENSE.md").exists():
    copyfile(package / "LICENSE.md", dest / "LICENSE.md")
print("Restored both PICO controller pairs and textures.")

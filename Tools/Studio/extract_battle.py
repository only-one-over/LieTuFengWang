"""Stage only local model/texture files. Never import third-party scripts or package settings."""
import gzip
import io
from pathlib import Path
import tarfile

root = Path(__file__).resolve().parents[2] / "Assets"
out = root / "ThirdParty/Synty/Battle"
packages = {
    "4015": "SM_Tree_Pine_01 SM_Tree_Pine_02 SM_Tree_Dead_01 SM_Rock_01 SM_Rock_Pile_04 SM_Plant_Bush_01 PolygonNature_01.png Leaves_Pine_Texture.png Tree_Dead_Branch.png",
    "4012": "SM_Wep_Rammer_01 SM_Wep_Catapult_01 SM_Prop_Ladder_01 "
            "SM_Prop_Crossbow_01 SM_Wep_Axe_01 SM_Wep_Shield_01 SM_Wep_Ballista_Mobile_01 "
            "SM_Bld_Preset_Tower_01_Optimized SM_Bld_Castle_Wall_01 SM_Bld_Castle_Battlements_01 SM_Prop_Sack_Stack_01 SM_Prop_Camp_Brazier_01 SM_Prop_Camp_Weapon_Rack_01 SM_Bld_Wooden_Tower_01 "
            "SM_Bld_Preset_House_01_A_Optimized SM_Prop_Market_Stall_01 SM_Prop_Market_Stall_03 SM_Bld_Tent_Round_01 SM_Bld_Tent_Small_01 SM_Prop_Barrel_01 SM_Veh_Cart_02 PolygonFantasyKingdom_Texture_01_A.png PolygonFantasyKingdom_Texture_02_A.png",
    "4030": "SM_Wep_Halberd_01 SM_Prop_Crate_01 Characters_POLYGON_Knights Characters_Texture_Blue.png Characters_Texture_Orange.png Texture_01.png",
}


def stage():
    for code, names in packages.items():
        package, = (root/"RawAssets").glob(code+"*/**/*.unitypackage")
        with tarfile.open(fileobj=io.BytesIO(gzip.decompress(package.read_bytes())), mode="r:") as archive:
            paths = {}
            for member in archive:
                if not member.name.endswith("/pathname"):
                    continue
                name = archive.extractfile(member).read().decode().splitlines()[0].split("/")[-1]
                paths.setdefault(name.lower(), []).append(member.name[:-8]+"asset")
            for name in names.split():
                name = name if name.endswith(".png") else name+".fbx"
                asset, = paths[name.lower()]
                data = archive.extractfile(asset).read()
                target = out/name
                if target.exists():
                    if data != target.read_bytes():
                        raise FileExistsError(target)
                    continue
                out.mkdir(exist_ok=True,parents=True)
                target.write_bytes(data)
                print(target.name)


if __name__ == "__main__":
    stage()

"""Stage the local Horse Pack without third-party scripts or settings."""
from extract_battle import root
import gzip
import io
import tarfile

out = root / "ThirdParty/Synty/Mounts"
out.mkdir(exist_ok=True, parents=True)
package, = (root / "RawAssets").glob("4043*/**/*.unitypackage")
names = {"SyntyHorse.FBX", *(f"Horse_{i:02}.png" for i in range(1, 11))}
with tarfile.open(fileobj=io.BytesIO(gzip.decompress(package.read_bytes())), mode="r:") as archive:
    for member in archive:
        if not member.name.endswith("/pathname"):
            continue
        name = archive.extractfile(member).read().decode().splitlines()[0].split("/")[-1]
        if name not in names:
            continue
        data = archive.extractfile(member.name[:-8] + "asset").read()
        target = out / name
        if not target.exists():
            target.write_bytes(data)
        elif target.read_bytes() != data:
            raise FileExistsError(target)
        names.remove(name)
if names:
    raise FileNotFoundError(names)

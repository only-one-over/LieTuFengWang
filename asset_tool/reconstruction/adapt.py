from pathlib import Path
root=Path("local/repo/tsr")
for name,old,new in [
 ("models/isosurface.py","from torchmcubes import marching_cubes",""),
 ("utils.py","import rembg",""),
 ("models/tokenizers/image.py","from huggingface_hub import hf_hub_download","def hf_hub_download(**kwargs): return 'local/dino.json'")]:
 p=root/name
 p.write_text(p.read_text(encoding='utf8').replace(old,new),encoding='utf8')

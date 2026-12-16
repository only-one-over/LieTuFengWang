"""Offline comparison. Run from this directory with Python 3.10 + CUDA torch."""
from pathlib import Path
import sys, time, json
sys.path[:0] = ['local/lib','local/packages','local/repo']
import numpy as np
import torch
import torch.nn.functional as F
from PIL import Image
from skimage.measure import marching_cubes
from scipy.ndimage import map_coordinates
import trimesh

# Fixed crop gates separate the four views. Axis order is down, back, right.
def inputs(n):
    sheet = np.asarray(Image.open('views.png').convert('RGBA'),dtype=np.float32)/255
    assert sheet.shape[:2] == (887,1774)
    views=[]
    for left,right,center in [(0,514,260),(514,897,673),(897,1414,1152),(1414,1774,1597)]:
        sample=np.zeros((1080,1080,4),np.float32)
        sample[98:985,540+left-center:540+right-center]=sheet[:,left:right]
        a=torch.from_numpy(sample).permute(2,0,1)[None]
        views.append(F.interpolate(a,size=n,mode='area')[0])
    return torch.stack(views).cuda()


def gaussian(n=128):
    views=inputs(n)
    colors=views[:,:3].permute(0,2,3,1)
    a=views[:,3]
    # Soft visual hull prior for the four assumed orthographic cameras.
    horizontal=(a[0]+a[2].flip(1))/2
    depth=(a[1]+a[3].flip(1))/2
    hull=horizontal[:,None,:]*depth[:,:,None]
    logits=torch.where(hull>.35,-1.,-8.).requires_grad_()
    opt=torch.optim.Adam([logits],lr=.15)
    # Each voxel center carries an isotropic Gaussian, sigma 0.85 grid steps.
    k=torch.exp(-.5*(torch.arange(-3,4,device='cuda')/.85)**2)
    k=k/k.sum()
    def density():
        d=logits.sigmoid()[None,None]
        for i in range(3):
            shape=[1,1,1]
            shape[i]=7
            d=F.conv3d(d,k.view(1,1,*shape),padding=tuple(3 if j==i else 0 for j in range(3)))
        return d[0,0]
    for step in range(101):
        d=density()
        front,side=1-(-d.sum(1)).exp(),1-(-d.sum(2)).exp()
        pred=torch.stack([front,side,front.flip(1),side.flip(1)])
        loss=F.mse_loss(pred,a)+.022*(d-hull*.52).square().mean()
        loss+=.035*sum(d.diff(dim=i).abs().mean() for i in range(3))
        opt.zero_grad()
        loss.backward()
        opt.step()
    print('projection mse',F.mse_loss(pred,a).item(),flush=True)
    np.savez_compressed('gaussians.npz',amplitudes=logits.detach().sigmoid().cpu().numpy(),sigma=.85)
    v,f,norm,_=marching_cubes(d.detach().cpu().numpy(),.155)
    z,y,x=v.T
    rgb=np.zeros_like(v)
    total=np.zeros_like(z)
    for i,(u,weight) in enumerate([(x,-norm[:,1]),(y,norm[:,2]),(n-1-x,norm[:,1]),(n-1-y,-norm[:,2])]):
        rgba=np.stack([map_coordinates(channel,[z,u],order=1) for channel in views[i].cpu().numpy()],axis=1)
        w=(np.maximum(weight,0)**3+.002)*rgba[:,3]
        rgb+=rgba[:,:3]*w[:,None]
        total+=w
    return np.stack([x,y,-z],1),f,rgb/np.maximum(total[:,None],1e-5)


def single(n=192):
    from tsr.system import TSR
    model=TSR.from_pretrained('local',config_name='config2.yaml',weight_name='checked.ckpt').eval().cuda()
    model.renderer.set_chunk_size(49152)
    image=inputs(512)[0]
    image=(image[:3]*image[3:]+.5*(1-image[3:])).permute(1,2,0)
    with torch.no_grad():
        code=model(image,device='cuda')[0]
        r=model.renderer.cfg.radius
        axis=torch.linspace(-r,r,n,device='cuda')
        def query(p,key):
            return model.renderer.query_triplane(model.decoder,p,code)[key].cpu().numpy()
        field=np.concatenate([query(torch.cartesian_prod(chunk,axis,axis),'density_act')
                              for chunk in axis.split(6)]).reshape(n,n,n)
        v,f,_,_=marching_cubes(field,25.)
        v=v.copy()*(2*r/(n-1))-r
        return v,f,query(torch.from_numpy(v).cuda(),'color')


if __name__=='__main__':
    from splats import splats
    method=sys.argv[1]
    start=time.perf_counter()
    vertices,faces,rgb={'gaussian':gaussian,'single':single,'splats':splats}[method]()
    mesh=trimesh.Trimesh(vertices,faces,vertex_colors=np.uint8(np.clip(rgb*255,0,255)),process=False)
    if mesh.volume<0:
        mesh.invert()
    mesh.export(method+'.ply')
    stats=dict(seconds=round(time.perf_counter()-start,2),peak_allocated_MiB=round(torch.cuda.max_memory_allocated()/2**20),
               triangles=len(mesh.faces),bounds=mesh.bounds.tolist(),watertight=bool(mesh.is_watertight))
    print(stats)
    Path(method+'.json').write_text(json.dumps(stats,indent=2))



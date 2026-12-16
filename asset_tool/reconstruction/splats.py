"""Orthographic Gaussian splatting with RGB, per-axis radii and alpha compositing."""
import torch
import numpy as np
import torch.nn.functional as F
from skimage.measure import marching_cubes
from scipy.ndimage import map_coordinates
from scipy.ndimage import gaussian_filter

def splats():
    from test_routes import inputs
    n=144
    target=inputs(n).permute(0,2,3,1)
    torch.manual_seed(12)
    # Initialize solid from silhouette pass, sample more densely near its boundary.
    field=np.load('gaussians.npz')['amplitudes']
    hull=F.interpolate(torch.tensor(field,device='cuda')[None,None],size=(n,n,n),mode='trilinear')[0,0]
    z,y,x=torch.where(hull>.15)
    pick=torch.randperm(len(z),device='cuda')[:22000]
    pos=torch.stack([x,y,z],1)[pick].float()
    rgb=target[0,pos[:,2].long(),pos[:,0].long(),:3]
    center=pos.requires_grad_()
    color=rgb.clamp(.02,.98).logit().requires_grad_()
    radii=torch.zeros_like(pos,requires_grad=True)
    alpha=torch.full_like(pos[:,:1],-1.2,requires_grad=True)
    opt=torch.optim.Adam([dict(params=[center],lr=.062),dict(params=[color],lr=.105),
                          dict(params=[radii,alpha],lr=.047)])
    steps=torch.arange(-3,4,device='cuda')
    offsets=torch.cartesian_prod(steps,steps)
    def params():
        return radii.sigmoid()*1.45+.34,alpha.sigmoid(),color.sigmoid()
    def render(i):
        size,opacity,albedo=params()
        x,y,z=center.T
        u,d=[(x,y),(y,-x),(n-1-x,-y),(n-1-y,x)][i]
        uv=torch.stack([u,z],1)
        st=size[:,[i%2,2]]
        # Stable pixel sort preserves front-to-back order within each ray.
        order=d.detach().argsort()
        loc=uv[order]
        xy=(loc.detach().round().long()[:,None]+offsets).clamp(0,n-1)
        delta=(xy-loc[:,None])/st[order,None]
        a=opacity[order]*torch.exp(-.5*delta.square().sum(2))
        pix=(xy[:,:,1]*n+xy[:,:,0]).flatten()
        idx=pix.argsort(stable=True)
        ray=pix[idx]
        a=a.flatten()[idx].clamp(max=.995)
        tau=-torch.log1p(-a)
        prior=tau.double().cumsum(0)-tau
        starts=torch.zeros(n*n,device='cuda',dtype=torch.long)
        starts.scatter_reduce_(0,ray,torch.arange(len(ray),device='cuda'),reduce='amin',include_self=False)
        weight=a*torch.exp(-(prior-prior[starts[ray]]).float())
        rgba=torch.cat((albedo,torch.ones_like(opacity)),1)
        return torch.zeros((n*n,4),device='cuda').index_add(0,ray,weight[:,None]*rgba[order[idx//49]]).view(n,n,4)
    for step in range(240):
        i=step%4
        pred=render(i)
        ref=target[i]
        truth=torch.cat((ref[:,:,:3]*ref[:,:,3:],ref[:,:,3:]),2)
        loss=(pred-truth).square().mean()+.00045*alpha.sigmoid().mean()+.00014*radii.square().mean()
        opt.zero_grad()
        loss.backward()
        opt.step()
        if step%60==0:print(step,loss.item(),flush=True)
    p=center.detach().cpu().numpy()
    scale,opacity,albedo=[v.detach().cpu().numpy() for v in params()]
    np.savez_compressed('splats.npz',xyz=p,rgb=albedo,opacity=opacity,sigma=scale)
    return surface(p,scale,opacity,albedo)

def surface(p,scale,opacity,albedo):
    # Sample the learned Gaussian mixture on a finer lattice, then contour it.
    res=216
    vol=np.zeros((res,res,res,4),np.float32)
    for point,s,a,c in zip(p*1.5,scale*1.5,opacity,albedo):
        lo=np.maximum(0,np.floor(point-3*s).astype(int))
        hi=np.minimum(res,np.ceil(point+3*s).astype(int)+1)
        if np.any(hi<=lo):continue
        k=[np.exp(-.5*((np.arange(l,h)-v)/r)**2) for l,h,v,r in zip(lo,hi,point,s)]
        density=a*k[0][:,None,None]*k[1][None,:,None]*k[2][None,None,:]
        vol[tuple(map(slice,lo,hi))]+=density[...,None]*np.r_[c,1.]
    vol=gaussian_filter(vol,(2.15,2.15,2.15,0))
    mass=vol[...,3]
    v,f,_,_=marching_cubes(mass,.095)
    rgb=np.stack([map_coordinates(vol[...,j],v.T,order=1) for j in range(4)],1)
    v[:,2]*=-1
    return v,f,rgb[:,:3]/np.maximum(rgb[:,3:],1e-6)



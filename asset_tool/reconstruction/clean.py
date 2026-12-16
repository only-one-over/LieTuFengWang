import time
from test_routes import np,trimesh
from splats import surface
from scipy.sparse.csgraph import connected_components
start=time.perf_counter()
data=np.load("splats.npz")
v,f,c=surface(data["xyz"],data["sigma"],data["opacity"],data["rgb"])
mesh=trimesh.Trimesh(v,f,vertex_colors=np.uint8(np.clip(c*255,0,255)),process=False)
if mesh.volume<0: mesh.invert()
print('extraction',time.perf_counter()-start)
for name,m in [('surface',mesh),('single_clean',trimesh.load('single.ply',process=False))]:
    n,labels=connected_components(m.edges_sparse,directed=False)
    m.update_faces(labels[m.faces[:,0]]==np.argmax(np.bincount(labels)))
    m.remove_unreferenced_vertices()
    print(name,n,len(m.faces),m.is_watertight,m.euler_number)
    m.export(name+'.ply')

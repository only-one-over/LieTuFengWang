import * as T from 'three';


const shapes = {
  box: () => new T.BoxGeometry(),
  barrel: () => new T.CylinderGeometry(.45, .5, 1, 8),
  peak: () => new T.ConeGeometry(.5, 1, 7),
  round: () => new T.SphereGeometry(.5, 9, 6),
};
type Shape = keyof typeof shapes;

// Batch primitives by geometry, assigning a new transform and dye to each part.
export class Parts {
  private batches = new Map<Shape, T.InstancedMesh>();
  private local = new T.Object3D();
  private root = new T.Object3D();
  private matrix = new T.Matrix4();
  private dye = new T.Color();
  constructor(private scene: T.Scene, private capacity: number, private emissive=0) {}
  reset() {
    for (const mesh of this.batches.values()) mesh.count = 0;
  }
  origin(x: number, y: number, z: number, yaw = 0) {
    this.root.position.set(x,y,z);
    this.root.rotation.y = -yaw;
    this.root.updateMatrix();
  }
  part(shape: Shape, color: number, x: number, y: number, z: number,
    w: number, h: number, l: number, pitch = 0, roll = 0, turn = 0) {
    let mesh = this.batches.get(shape);
    if (!mesh) {
      mesh = new T.InstancedMesh(shapes[shape](), new T.MeshLambertMaterial({ flatShading: true, emissive:this.emissive }), this.capacity);
      mesh.frustumCulled = false;
      mesh.count = 0;
      this.scene.add(mesh);
      this.batches.set(shape, mesh);
    }
    this.local.position.set(x,y,z);
    this.local.rotation.set(pitch,turn,roll);
    this.local.scale.set(w,h,l);
    this.local.updateMatrix();
    mesh.setMatrixAt(mesh.count, this.matrix.multiplyMatrices(this.root.matrix, this.local.matrix));
    mesh.setColorAt(mesh.count++, this.dye.setHex(color));
  }
  flush() {
    for (const mesh of this.batches.values()) {
      mesh.instanceMatrix.needsUpdate = true;
      if (mesh.instanceColor) mesh.instanceColor.needsUpdate = true;
    }
  }
}

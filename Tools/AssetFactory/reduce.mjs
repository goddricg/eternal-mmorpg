import {NodeIO} from '@gltf-transform/core';
import {MeshoptDecoder,MeshoptSimplifier as opt} from 'meshoptimizer';
import {ALL_EXTENSIONS} from '@gltf-transform/extensions';
import {prune,dequantize} from '@gltf-transform/functions';
import {existsSync} from 'node:fs';
const [src,dest,limit]=process.argv.slice(2);
if(existsSync(dest)||!(+limit>0)) throw Error("Check output and budget");
await Promise.all([opt.ready,MeshoptDecoder.ready]);
const io=new NodeIO().registerExtensions(ALL_EXTENSIONS).registerDependencies({'meshopt.decoder':MeshoptDecoder});
const doc=await io.read(src);
await doc.transform(dequantize());
for(const e of doc.getRoot().listExtensionsUsed()) if(e.extensionName==='EXT_meshopt_compression')e.dispose();
const parts=doc.getRoot().listMeshes().flatMap(m=>m.listPrimitives());
if(doc.getRoot().listAnimations().length||doc.getRoot().listSkins().length)throw Error("Static only");
const count=parts.reduce((n,p)=>n+p.getIndices().getCount(),0);
for(const p of parts){
 const pos=p.getAttribute('POSITION'), uv=p.getAttribute('TEXCOORD_0');
 if(!uv||p.getMode()!==4||p.listTargets().length)throw Error("Expected static textured triangles");
 const old=p.getIndices().getArray(), target=Math.floor(limit*old.length/count)*3;
 if(old.length<=target)continue;
 const [indices,error]=opt.simplifyWithAttributes(new Uint32Array(old),pos.getArray(),3,uv.getArray(),2,[0.1,0.1],null,target,0.02,['Prune','RegularizeLight']);
 const [remap,n]=opt.compactMesh(indices);
 for(const name of p.listSemantics()){
  const a=p.getAttribute(name),data=a.getArray(),w=a.getElementSize();
  const out=new data.constructor(n*w);
  for(let i=0;i<remap.length;i++)if(remap[i]<n)for(let j=0;j<w;j++)out[w*remap[i]+j]=data[i*w+j];
  p.setAttribute(name,a.clone().setArray(out));
 }
 p.setIndices(p.getIndices().clone().setArray(indices));
 console.log(JSON.stringify({before:old.length/3,after:indices.length/3,error,vertices:n,target:target/3}));
}
await doc.transform(prune());
await io.write(dest,doc);
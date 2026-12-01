const g=Process.getModuleByName('gdi32.dll');
function f(n,r,a){return new NativeFunction(g.getExportByName(n),r,a,'stdcall');}
const dc=f('CreateCompatibleDC','pointer',['pointer']),dib=f('CreateDIBSection','pointer',['pointer','pointer','uint','pointer','pointer','uint']),sel=f('SelectObject','pointer',['pointer','pointer']),del=f('DeleteObject','bool',['pointer']),dd=f('DeleteDC','bool',['pointer']),flush=f('GdiFlush','bool',[]),stretch=f('StretchDIBits','int',['pointer','int','int','int','int','int','int','int','int','pointer','pointer','uint','uint']),blit=f('BitBlt','bool',['pointer','int','int','int','int','pointer','int','int','uint']);
let once=false;Interceptor.attach(ptr('0x55d824'),{onEnter(){if(once)return;once=true;
const p=ptr('0x75c0e8').readPointer().add(4),d=p.add(0x1c).readPointer(),bits=d.add(12).readPointer(),info=d.add(16).readPointer(),bitmap=d.add(8).readPointer();
const dst=dc(ptr(0)),src=dc(ptr(0)),bi=Memory.alloc(40),out=Memory.alloc(Process.pointerSize);bi.writeByteArray(new Uint8Array(40));bi.writeU32(40);bi.add(4).writeS32(3036);bi.add(8).writeS32(-1844);bi.add(12).writeU16(1);bi.add(14).writeU16(32);
const b=dib(dst,bi,0,out,ptr(0),0),old=sel(dst,b),oldSrc=sel(src,bitmap),hasSrc=!oldSrc.isNull()&&!oldSrc.equals(ptr(-1));
try{const rows=[];for(let i=0;i<3;i++){let t=Date.now();const n=stretch(dst,0,0,3036,1844,64,2288-64-1844,3036,1844,bits,info,0,0xcc0020);flush();rows.push({path:'StretchDIBits-to-DIB32',ms:Date.now()-t,rows:n});}
const reference=hasSrc?new Uint32Array(out.readPointer().readByteArray(3036*1844*4)):null;
if(hasSrc){for(let i=0;i<3;i++){const t=Date.now();const ok=blit(dst,0,0,3036,1844,src,64,64,0xcc0020);flush();rows.push({path:'BitBlt-from-native-DIB',ms:Date.now()-t,ok});}const actual=new Uint32Array(out.readPointer().readByteArray(3036*1844*4));let differences=0;for(let i=0;i<actual.length;i++)if((actual[i]&0xffffff)!==(reference[i]&0xffffff))differences++;rows.push({pixelDifferences:differences});}
send({selectedNativeBitmap:hasSrc,rows});}
finally{if(hasSrc)sel(src,oldSrc);sel(dst,old);del(b);dd(dst);dd(src);}}});

"""Threadbare's backless jumper: fits it to both of the game's bodies, with skin weights, and packs it with its trousers.

The jumper is "g2_halter_knit", made by our own asset generator (character-gen, its "soft_static" outfit): its cut and
knit are kept as they are, and only the dye changes. Five steps, all with the same work folder:

    blender -b --factory-startup -P scripts/costumes/fit_knit.py -- extract <work> <soft_static>    reads the generator's outfit.glb
    python3 scripts/costumes/fit_knit.py fit  <work> <soft_static>                    onto the bodies; writes body/knit*.obj
    blender -b --factory-startup -P scripts/costumes/gen_biome_kits.py -- knit <work>/body/knit.obj <work>/biome
    python3 scripts/costumes/fit_knit.py pack <work> <soft_static>                    writes sw/out/knit_*: the models go in
                                              scripts/costumes/models, the pictures in Costumes/kits
    python3 scripts/costumes/fit_knit.py skin <work> <soft_static>                    writes sw/out/threadbare_*: the bodies' skin
                                              without the underwear where the back and sides are open. What the sweater
                                              covers stays covered. They go in Costumes/textures

<work>/ex holds the game's bare body and feet for both sexes (f_common_body_body.npz and so on: V, UV, F, bones, B bind
poses, BI/BW weights), read from the game's own files with UnityPy. They aren't ours, so they aren't here.
<work>/sw/tex_playerFemaleBody.png, _N and _RMOS (and playerMaleBody) are its skin textures, for skin.
fit, pack and skin need numpy, scipy and Pillow.
"""
import os
import sys

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
STEP, WORK, SOFT = ARGS[0], os.path.join(ARGS[1], ""), os.path.join(ARGS[2], "")
for d in ("sw/out", "body", "biome"):
    os.makedirs(WORK + d, exist_ok=True)


def extract():
    import bpy,numpy as np
    S=WORK+'sw/'; R=SOFT
    bpy.ops.wm.read_factory_settings(use_empty=True); bpy.ops.import_scene.gltf(filepath=R+'outfit.glb')
    out={}
    for n,k in(('g2_halter_knit.001','knit'),('GEO-body','body')):
        o=bpy.data.objects[n]; me=o.data; me.calc_loop_triangles(); M=np.array(o.matrix_world)
        v=np.empty(len(me.vertices)*3); me.vertices.foreach_get('co',v); v=v.reshape(-1,3)@M[:3,:3].T+M[:3,3]
        T=np.empty(len(me.loop_triangles)*3,int); me.loop_triangles.foreach_get('loops',T); L=np.empty(len(me.loops),int); me.loops.foreach_get('vertex_index',L)
        N=np.empty(len(me.loops)*3); me.corner_normals.foreach_get('vector',N); out[k+'V']=v; out[k+'T']=T.reshape(-1,3); out[k+'L']=L; out[k+'N']=N.reshape(-1,3)@M[:3,:3].T
        for i,u in enumerate(me.uv_layers): a=np.empty(len(me.loops)*2); u.data.foreach_get('uv',a); out[k+'U%d'%i]=a.reshape(-1,2)
    np.savez(S+'src.npz',**out)


def fit():
    import numpy as np
    from scipy.spatial import ConvexHull,cKDTree
    from scipy.ndimage import gaussian_filter
    S=WORK
    c=lambda V:np.stack([-V[:,0],-V[:,2],V[:,1]],1)      # game <-> z up, facing -y (its own inverse up to order)
    f=np.load(S+'ex/f_common_body_body.npz'); m=np.load(S+'ex/m_common_body_body.npz'); s=np.load(S+'sw/src.npz')
    bones=list(f['bones']); BI,BW=f['BI'].astype(int),f['BW'].astype(float)
    arm=np.array([any(k in b for k in('Arm','Hand','Thumb','Index','Middle','Ring','Pinky','Finger')) for b in bones]); isarm=(arm[BI]*BW).sum(1)>.5
    def dense(V,F,keep):
        T=V[F[keep[F].all(1)]]; w=np.array([(i/6,j/6,1-(i+j)/6) for i in range(7) for j in range(7-i)]); return np.einsum('wk,tkc->twc',w,T).reshape(-1,3)
    ZS=np.arange(.55,1.72,.01); TH=np.radians(np.arange(0,360,3))
    def hulls(P,cen,h=.012):
        R=np.full((len(ZS),len(TH)),np.nan)
        for i,z in enumerate(ZS):
            q=P[abs(P[:,2]-z)<h][:,:2]
            if len(q)<20 or np.ptp(q[:,0])<.1: continue
            q=q-[0,cen(z)]
            q=np.vstack([q,q*[-1,1]]); H=ConvexHull(q); n,o=H.equations[:,:2],H.equations[:,2]; d=np.stack([np.sin(TH),-np.cos(TH)],1)
            nd=n@d.T; t=np.where(nd>1e-9,-o[:,None]/np.where(nd>1e-9,nd,1),np.inf); R[i]=t.min(0)
        for j in range(len(TH)):
            g=~np.isnan(R[:,j]); R[:,j]=np.interp(ZS,ZS[g],R[g,j])
        return gaussian_filter(R,(1.2,1),mode=('nearest','wrap'))
    def look(R,z,a):
        i=np.clip((z-ZS[0])/.01,0,len(ZS)-1.001); j=(np.degrees(a)%360)/3; i0,j0=i.astype(int),j.astype(int); u,v=i-i0,j-j0; j1=(j0+1)%len(TH); j0%=len(TH)
        return (R[i0,j0]*(1-u)+R[i0+1,j0]*u)*(1-v)+(R[i0,j1]*(1-u)+R[i0+1,j1]*u)*v
    K=s['knitV']; kb=s['bodyV']; sc=lambda z:np.interp(z,[.65,.85,1.1,1.2,1.3],[-.005,-.005,-.035,-.055,-.03]); tc=lambda z:np.interp(z,[.78,1.0,1.2,1.37,1.5],[.045,.050,.012,-.005,.03])
    FV=c(f['V']); tor=~isarm&(np.abs(FV[:,0])<np.where(FV[:,2]>1.30,.19,.215)); 
    srcP=np.vstack([K[K[:,2]<1.30],kb[(kb[:,2]<1.36)&(abs(kb[:,0])<np.interp(kb[:,2],[1.0,1.2,1.3],[.2,.150,.150]))]])
    Rs=hulls(srcP,sc); Rt=hulls(dense(FV,f['F'],tor),tc)
    zmap=lambda z:np.interp(z,[.656,.76,.854,1.07,1.17,1.293,1.353,1.437],[.785,.895,.985,1.205,1.365,1.475,1.525,1.622])
    def warp(P):
        z=P[:,2]; a=np.arctan2(P[:,0],-(P[:,1]-sc(z))); r=np.hypot(P[:,0],P[:,1]-sc(z)); Z=zmap(z)
        q=look(Rt,Z,a)+.013+(r-look(Rs,z,a)); A=np.stack([np.sin(a)*q,tc(Z)-np.cos(a)*q,Z],1)
        B=np.stack([P[:,0]*1.12,(P[:,1]+.03)*1.10+.012,Z],1); k=np.clip((z-1.235)/.07,0,1)[:,None]; k=k*k*(3-2*k); return A*(1-k)+B*k
    W=warp(K)
    gap=lambda z:np.interp(z,[1.06,1.10],[.012,.007])  # room for the trousers
    def clear(W,V,F,gap,it=3):  # out of the body
        P=dense(V,F,np.ones(len(V),bool)); T=V[F]; n=np.cross(T[:,1]-T[:,0],T[:,2]-T[:,0]); n/=np.linalg.norm(n,axis=1)[:,None]+1e-12
        vn=np.zeros_like(V); [np.add.at(vn,F[:,i],n) for i in range(3)]; vn/=np.linalg.norm(vn,axis=1)[:,None]+1e-12
        if (vn*(V-[0,.03,0])*[1,1,0]).sum()<0: vn=-vn
        N=dense(vn,F,np.ones(len(V),bool)); t=cKDTree(P); G=cKDTree(W); 
        for _ in range(it):
            d,i=t.query(W,k=6); n=N[i].mean(1); n/=np.linalg.norm(n,axis=1)[:,None]; h=((W-P[i].mean(1))*n).sum(1); need=np.where(d[:,0]<.05,np.clip(gap(W[:,2])-h,0,.05),0)
            D,j=G.query(W,k=24); need=np.maximum(need,(need[j]*np.exp(-(D/.012)**2)).sum(1)/np.exp(-(D/.012)**2).sum(1)); W=W+n*need[:,None]; print('pushed',(need>1e-4).mean().round(3),need.max().round(4))
        return W
    W=clear(W,FV,f['F'],gap)
    MV=c(m['V']); t=cKDTree(FV[tor]); ti=np.nonzero(tor)[0]
    def carry(P):  # what moves the female body to the male one, smoothly
        d,i=t.query(P,k=40); w=1/(d**2+.0009); w/=w.sum(1)[:,None]; return P+((MV-FV)[ti[i]]*w[:,:,None]).sum(1)
    Wm=clear(carry(W),MV,m['F'],gap)
    np.savez(S+'sw/fit.npz',f=W,m=Wm)
    L=s['knitL']; T=s['knitT']; VT=L[T]
    # the dressed body to sculpt on, and the bare one for the trousers
    def wr(p,parts):
        k=1; o=open(p,'w')
        for V,F in parts:
            for v in V: o.write('v %.5f %.5f %.5f\n'%(v[0],v[2],-v[1]))
            for t_ in F: o.write('f %d %d %d\n'%(t_[0]+k,t_[1]+k,t_[2]+k))
            k+=len(V)
    FF=f['F'][:,::-1]; feet=np.load(S+'ex/f_common_feet_feet.npz')
    wr(S+'body/knit.obj',[(FV,FF),(W,VT),(c(feet['V']),feet['F'][:,::-1])]); wr(S+'body/knit_bare.obj',[(FV,FF)])


def pack():
    import numpy as np,gzip,io,json,sys
    from PIL import Image
    from scipy.spatial import cKDTree
    from scipy.ndimage import distance_transform_edt
    S=WORK; TEX=SOFT+'tex/'; OUT=S+'sw/out/'
    c=lambda V:np.stack([-V[:,0],-V[:,2],V[:,1]],1); g_=lambda V:np.stack([-V[:,0],V[:,2],-V[:,1]],1)   # to and from the game's axes
    body={x:np.load(S+f'ex/{x}_common_body_body.npz') for x in'fm'}; feet={x:np.load(S+f'ex/{x}_common_feet_feet.npz') for x in'fm'}; hands={x:np.load(S+f'ex/{x}_common_hands_hands.npz') for x in'fm'}
    s=np.load(S+'sw/src.npz'); fit=np.load(S+'sw/fit.npz'); L,T=s['knitL'],s['knitT']; VT=L[T]; n=len(s['knitV'])
    U0=np.zeros((n,2)); U0[L]=s['knitU0']; U1=np.zeros((n,2)); U1[L]=s['knitU1']
    N=2048
    if True:
        load=lambda f,m='RGB',r=Image.LANCZOS:np.asarray(Image.open(TEX+f).convert(m).resize((N,N),r)).astype(np.float32)/255
        # which way and how far the second UVs (metres of yarn) run at each texel of the first
        G=np.zeros((N,N,2),np.float32); J=np.zeros((N,N,4),np.float32); hit=np.zeros((N,N),bool); px=U0*N; px[:,1]=N-px[:,1]
        for t in VT:
            a,b,d=px[t]; e1,e2=b-a,d-a; D=e1[0]*e2[1]-e1[1]*e2[0]
            if abs(D)<1e-9: continue
            x0,y0=np.floor(np.minimum(np.minimum(a,b),d)).astype(int); x1,y1=np.ceil(np.maximum(np.maximum(a,b),d)).astype(int); x0,y0=max(x0,0),max(y0,0)
            Y,X=np.mgrid[y0:min(y1+1,N),x0:min(x1+1,N)]; qx,qy=X+.5-a[0],Y+.5-a[1]; u=(qx*e2[1]-qy*e2[0])/D; v=(e1[0]*qy-e1[1]*qx)/D; ok=(u>=-.02)&(v>=-.02)&(u+v<=1.02)
            if not ok.any(): continue
            A,B=U1[t[1]]-U1[t[0]],U1[t[2]]-U1[t[0]]; q=U1[t[0]]+u[ok][:,None]*A+v[ok][:,None]*B; G[Y[ok],X[ok]]=q; hit[Y[ok],X[ok]]=True
            E=np.linalg.inv(np.stack([U0[t[1]]-U0[t[0]],U0[t[2]]-U0[t[0]]],1)); J[Y[ok],X[ok]]=(np.stack([A,B],1)@E).ravel()
        w=np.asarray(Image.open(TEX+'weave_knit.png').convert('RGB')).astype(np.float32)/255*2-1; R=6.667; h,k=w.shape[:2]
        X=((G[...,0]*R)%1*k).astype(int)%k; Y=((1-(G[...,1]*R)%1)*h).astype(int)%h; W=w[Y,X]; sl=-W[...,:2]/np.maximum(W[...,2:],.25)
        i=distance_transform_edt(~hit,return_distances=False,return_indices=True)
        tx=J[...,[0,2]]; ty=J[...,[1,3]]; unit=lambda v:v/np.maximum(np.linalg.norm(v,axis=-1,keepdims=True),1e-9); mask=load('g2_halter_knit_weave_mask.png','L')
        dx=(sl*unit(tx)).sum(-1)*mask; dy=(sl*unit(ty)).sum(-1)*mask; dx,dy=dx[tuple(i)],dy[tuple(i)]
        m=load('g2_halter_knit_normal.png')*2-1; mz=np.maximum(m[...,2],.2); nx=m[...,0]/mz-dx*.8; ny=m[...,1]/mz-dy*.8; r=1/np.sqrt(nx*nx+ny*ny+1); nor=np.stack([nx*r,ny*r,r],-1)*.5+.5
        # only the dye changes: the flecks and shading of the wool stay
        col=load('g2_halter_knit_colour.png'); lin=np.where(col<=.04045,col/12.92,((col+.055)/1.055)**2.4); y=lin@np.array([.2126,.7152,.0722],np.float32); y=y/np.median(y[hit])
        dye=np.array([.108,.017,.012]); fleck=np.array([.30,.13,.09]); k_=np.clip((y-1.25)/1.6,0,1)[...,None]; out=np.minimum(y,1.6)[...,None]*dye*(1-k_)+fleck*k_
        # stitches lie dark in their gaps
        slope=np.hypot(dx,dy); out*=(1-.28*np.clip(slope,0,1))[...,None]; col=np.clip(out,0,1); col=np.where(col<=.0031308,col*12.92,1.055*col**(1/2.4)-.055)
        o=load('g2_halter_knit_orm.png'); rmo=np.stack([o[...,1],o[...,2]*0,o[...,0]],-1); gl=load('g2_halter_knit_glow.png','L'); gl=np.clip(gl/max(np.percentile(gl[gl>.05],90),.01),0,1)
        glow=np.repeat(gl[...,None],3,-1)
        im=lambda a:Image.fromarray((np.clip(a,0,1)*255+.5).astype(np.uint8))
        for a,k in((col,'col'),(nor,'n'),(rmo,'rmo'),(glow,'glow')):
            A=Image.new('RGB',(2*N,N)); A.paste(Image.open(S+f'biome/knit_{k}.jpg').convert('RGB').resize((N,N),Image.LANCZOS),(0,0)); A.paste(im(a),(N,0)); A.save(OUT+f'knit_{k}.jpg',quality=92,subsampling=0)
        print('textures',hit.mean().round(3))
    # ---- meshes
    def read(p):
        out=[];k=1
        for l in open(p):
            q=l.split()
            if not q or q[0][0]=='#': continue
            if q[0]=='o': k+=len(out[-1][1]) if out else 0; out.append((q[1],[],[],[],[]))
            elif q[0]=='f': out[-1][4].append([int(x.split('/')[0])-k for x in q[1:4]])
            elif q[0] in('v','vn','vt'): out[-1][{'v':1,'vn':2,'vt':3}[q[0]]].append([float(x) for x in q[1:]])
        return [(a,*[np.array(x) for x in b]) for a,*b in out]
    sc=read(S+'biome/knit.obj')
    names=[str(b) for b in body['f']['bones']]
    def base(x):  # everything the skin is made of, with weights
        V=[];W=[]
        for z in(body[x],):
            w=np.zeros((len(z['V']),len(names)),np.float32); idx=np.array([names.index(str(b)) for b in z['bones']]); 
            for k in range(z['BI'].shape[1]): np.add.at(w,(np.arange(len(w)),idx[z['BI'][:,k].astype(int)]),z['BW'][:,k])
            V.append(c(z['V']));W.append(w)
        return np.vstack(V),np.vstack(W)
    BV={x:base(x) for x in'fm'}; assert BV['f'][0].shape==BV['m'][0].shape
    arm=np.array([any(k in b.lower() for k in('arm','hand','thumb','index','middle','ring','pinky','elbow','wrist','weapon','shoulder_')) for b in names])
    def weights(x,P,wide):
        V,W=BV[x]; keep=np.nonzero(W[:,arm].sum(1)<.4)[0]; t=cKDTree(V[keep]); d,i=t.query(P,k=48); w=np.exp(-((d-d[:,:1])/wide)**2); w/=w.sum(1)[:,None]
        q=(W[keep][i]*w[:,:,None]).sum(1); q[:,arm]=0; q/=q.sum(1)[:,None]; o=np.argsort(-q,1)[:,:4]; v=np.take_along_axis(q,o,1); v[v<.02]=0; return o,v/v.sum(1)[:,None]
    def carry(P):
        V=BV['f'][0]; M=BV['m'][0]; d,i=cKDTree(V).query(P,k=40); w=1/(d**2+.0004); w/=w.sum(1)[:,None]; return P+((M-V)[i]*w[:,:,None]).sum(1)
    def normals(V,F,key):
        _,u=np.unique(key.round(5),axis=0,return_inverse=True); u=u.ravel(); q=np.cross(V[F[:,1]]-V[F[:,0]],V[F[:,2]]-V[F[:,0]]); a=np.zeros((u.max()+1,3))
        for i in range(3): np.add.at(a,u[F[:,i]],q)
        return (a/(np.linalg.norm(a,axis=1)[:,None]+1e-12))[u]
    print('winding',[(a,np.sign((np.cross(v[f[:,1]]-v[f[:,0]],v[f[:,2]]-v[f[:,0]])*vn[f[:,0]]).sum(1)).mean().round(2)) for a,v,vn,vt,f in sc][:4])
    for x,sex in(('f','Female'),('m','Male')):
        P=[]
        for a,v,vn,vt,f in sc:
            V=c(v)
            if x=='m': V=carry(V)
            P.append((a,V,None if x=='m' else c(vn),vt*[.5,1],f,v,.012))
        P.append(('jumper@*',fit[x],None,U0*[.5,1]+[.5,0],VT[:,::-1],g_(s['knitV']),.035))
        out=io.StringIO(); k=1; out.write('# Made by scripts/costumes/fit_knit.py\n'); used={}
        soft=[]
        for a,V,vn,vt,f,key,wide in P:
            if a.endswith('@*'): o,w=weights(x,V,wide); soft.append((o,w)); [used.setdefault(int(b),0) for b in np.unique(o[w>0])]
        for b in used: out.write('b '+names[b]+' '+' '.join('%.6f'%q for q in body[x]['B'][b][:3].ravel())+'\n')
        si=iter(soft)
        for a,V,vn,vt,f,key,wide in P:
            G=g_(V); nn=normals(G,f,key); 
            ref=g_(vn) if vn is not None else None
            if ref is not None: nn=ref
            elif a!='jumper@*' : pass
            cr=(np.cross(G[f[:,1]]-G[f[:,0]],G[f[:,2]]-G[f[:,0]])*nn[f[:,0]]).sum(1); print(sex,a,len(V),len(f),'agree %.2f'%(cr>0).mean())
            out.write('o '+a+'\n'); o,w=next(si) if a.endswith('@*') else (None,None)
            for i,p in enumerate(G):
                out.write('v %.4f %.4f %.4f\n'%tuple(p))
                if o is not None: out.write('w '+' '.join('%s %.3f'%(names[b],q) for b,q in zip(o[i],w[i]) if q>0)+'\n')
            for p in nn: out.write('vn %.3f %.3f %.3f\n'%tuple(p))
            for p in vt: out.write('vt %.5f %.5f\n'%tuple(p))
            for t in f+k: out.write('f %d/%d/%d %d/%d/%d %d/%d/%d\n'%(t[0],t[0],t[0],t[1],t[1],t[1],t[2],t[2],t[2]))
            k+=len(V)
        d=out.getvalue().encode()
        with open(OUT+f'knit_{sex}.obj.gz','wb') as r,gzip.GzipFile(filename='',mode='wb',fileobj=r,mtime=0) as z: z.write(d)


def skin():
    import numpy as np,os,sys
    from PIL import Image
    from scipy.spatial import cKDTree
    from scipy.ndimage import gaussian_filter,binary_dilation,binary_opening,distance_transform_edt
    S=WORK; OUT=S+'sw/out/'; c=lambda V:np.stack([-V[:,0],-V[:,2],V[:,1]],1); N=2048
    fit=np.load(S+'sw/fit.npz')
    def one(x,sex):
        z=np.load(S+f'ex/{x}_common_body_body.npz'); V=c(z['V']); F=z['F']; px=z['UV'].copy(); px[:,0]*=N; px[:,1]=(1-px[:,1])*N
        n=np.cross(V[F[:,1]]-V[F[:,0]],V[F[:,2]]-V[F[:,0]]); vn=np.zeros_like(V); [np.add.at(vn,F[:,i],n) for i in range(3)]; vn/=np.linalg.norm(vn,axis=1)[:,None]+1e-12
        if (vn*(V-[0,.03,0])*[1,1,0]).sum()<0: vn=-vn
        P=np.zeros((N,N,3),np.float32); Q=np.zeros_like(P); hit=np.zeros((N,N),bool)
        for t in F:
            a,b,d=px[t]; e1,e2=b-a,d-a; D=e1[0]*e2[1]-e1[1]*e2[0]
            if abs(D)<1e-9: continue
            x0,y0=np.maximum(np.floor(px[t].min(0)).astype(int),0); x1,y1=np.minimum(np.ceil(px[t].max(0)).astype(int),N-1)
            Y,X=np.mgrid[y0:y1+1,x0:x1+1]; qx,qy=X+.5-a[0],Y+.5-a[1]; u=(qx*e2[1]-qy*e2[0])/D; v=(e1[0]*qy-e1[1]*qx)/D; ok=(u>=-.01)&(v>=-.01)&(u+v<=1.01)
            u,v=u[ok][:,None],v[ok][:,None]; P[Y[ok],X[ok]]=V[t[0]]*(1-u-v)+V[t[1]]*u+V[t[2]]*v; Q[Y[ok],X[ok]]=vn[t[0]]*(1-u-v)+vn[t[1]]*u+vn[t[2]]*v; hit[Y[ok],X[ok]]=True
        nm='playerFemaleBody' if x=='f' else 'playerMaleBody'
        A={k:np.stack([np.asarray(b.resize((N,N),Image.LANCZOS)) for b in Image.open(S+f'sw/tex_{nm}{k}.png').convert('RGBA').split()],-1).astype(np.float32) for k in('','_N','_RMOS')}
        zz=P[...,2]; fabric=hit&(A[''][...,3]<60)&(((zz>1.12)&(zz<1.46)&(x=='f'))|((zz>.74)&(zz<1.14)))   # their alpha marks the cloth: no skin tint there
        fabric=binary_dilation(binary_opening(fabric,iterations=2),iterations=11)
        # what the sweater hides, by a margin
        idx=np.argwhere(fabric&hit&(zz>1.12)); keep=np.zeros((N,N),bool)
        if len(idx):
            tr=cKDTree(fit[x]); g=np.argwhere(hit&(zz>1.1)&(zz<1.5)&(abs(P[...,0])<.2)); g=g[::23]; p,q=P[g[:,0],g[:,1]],Q[g[:,0],g[:,1]]
            cov=np.zeros(len(g),bool)
            for h in(.008,.014,.02,.028,.038,.05): d,_=tr.query(p+q*h,distance_upper_bound=.011); cov|=np.isfinite(d)
            bare=cKDTree(p[~cov]); d,_=bare.query(P[idx[:,0],idx[:,1]]); keep[idx[:,0],idx[:,1]]=(d>.03)&(P[idx[:,0],idx[:,1],1]<.03)
        low=.972 if x=='f' else .942   # just under the waist of the pants
        keep|=hit&(zz<low); kill=fabric&hit&~keep; print(sex,'fabric',(fabric&hit).sum(),'cleared',kill.sum(),'kept in front',(keep&fabric&(zz>1.12)).sum())
        good=hit&~fabric&(zz>.7)&(zz<1.5)&(abs(P[...,0])<.24); k=np.argwhere(kill); G=np.argwhere(good)[::37]
        T=cKDTree(P[G[:,0],G[:,1]]); d,i=T.query(P[k[:,0],k[:,1]],k=60,workers=8); 
        same=(Q[k[:,0],k[:,1]][:,None]*Q[G[:,0],G[:,1]][i]).sum(-1).clip(.05,1); w=same/(d+.004)**2; w/=w.sum(1)[:,None]
        # a clean patch of back, for the grain
        pt=np.argwhere(good&(abs(P[...,0])<.09)&(abs(P[...,0])>.03)&(P[...,1]>.05)&(abs(zz-1.17)<.03)); cy,cx=np.median(pt,0).astype(int); R=60
        soft=gaussian_filter(kill.astype(np.float32),2.5)[...,None]
        for name,a in A.items():
            den=gaussian_filter(good.astype(np.float32),6)+1e-4; lo=np.stack([gaussian_filter(a[...,j]*good,6)/den for j in range(4)],-1); hi=(a-np.stack([gaussian_filter(a[...,j],6) for j in range(4)],-1))[cy-R:cy+R,cx-R:cx+R]
            hi=np.vstack([np.hstack([hi,hi[:,::-1]]),np.hstack([hi,hi[:,::-1]])[::-1]]); f=np.zeros_like(a); L=lo[G[:,0],G[:,1]]
            f[k[:,0],k[:,1]]=np.einsum('nk,nkc->nc',w,L[i]); s=gaussian_filter(kill.astype(np.float32),5)+1e-4; f=np.where(kill[...,None],np.stack([gaussian_filter(f[...,j]*kill,5)/s for j in range(4)],-1),0)
            f[kill]+=hi[k[:,0]%(2*R),k[:,1]%(2*R)]*.8
            o=np.where(kill[...,None],f,a); dist,ii=distance_transform_edt(~hit,return_indices=True); near=(dist>0)&(dist<14)&binary_dilation(kill,iterations=16); o[near]=o[ii[0][near],ii[1][near]]
            im=Image.fromarray(np.clip(o,0,255).astype(np.uint8),'RGBA'); 
            if name: im=Image.merge('RGBA',[b.resize((N//2,N//2),Image.BOX) for b in im.split()])
            im.save(OUT+f'threadbare_{sex}_body'+{'':'','_N':'_n','_RMOS':'_masks'}[name]+'.png')
    for q in (('f','Female'),('m','Male')): one(*q)


if __name__ == "__main__":
    {"extract": extract, "fit": fit, "pack": pack, "skin": skin}[STEP]()

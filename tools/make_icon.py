# Génère Studia.ico depuis le rendu PNG du logo (tools/studia-logo.svg, rendu sur Mac avec qlmanage).
# Usage : qlmanage -t -s 1024 -o . tools/studia-logo.svg ; python3 tools/make_icon.py studia-logo.svg.png dossier

import zlib, struct, sys, math, subprocess, os
src, outdir = sys.argv[1], sys.argv[2]
d = open(src,'rb').read()
i=8; idat=b''
while i < len(d):
    l=struct.unpack('>I',d[i:i+4])[0]; t=d[i+4:i+8]
    if t==b'IHDR': w,h=struct.unpack('>II',d[i+8:i+16])
    if t==b'IDAT': idat+=d[i+8:i+8+l]
    i+=12+l
raw=zlib.decompress(idat); bpp=4; stride=w*4
rows=[]; prev=bytearray(stride); p=0
for y in range(h):
    f=raw[p]; line=bytearray(raw[p+1:p+1+stride]); p+=1+stride
    if f==1:
        for x in range(bpp,stride): line[x]=(line[x]+line[x-bpp])&255
    elif f==2:
        for x in range(stride): line[x]=(line[x]+prev[x])&255
    elif f==3:
        for x in range(stride): line[x]=(line[x]+((line[x-bpp] if x>=bpp else 0)+prev[x])//2)&255
    elif f==4:
        for x in range(stride):
            a=line[x-bpp] if x>=bpp else 0; b=prev[x]; c=prev[x-bpp] if x>=bpp else 0
            pa=abs(b-c); pb=abs(a-c); pc=abs(a+b-2*c)
            pr=a if pa<=pb and pa<=pc else (b if pb<=pc else c)
            line[x]=(line[x]+pr)&255
    rows.append(line); prev=line
# masque carré arrondi (x=16..1008, r=230 à l'échelle)
s=w/1024; x0=16*s; x1=1008*s; r=230*s
for y in range(h):
    row=rows[y]; fy=y+0.5
    for x in range(w):
        fx=x+0.5
        dx=max(x0+r-fx,0,fx-(x1-r)); dy=max(x0+r-fy,0,fy-(x1-r))
        if fx<x0 or fx>x1 or fy<x0 or fy>x1: cov=0.0
        elif dx>0 and dy>0: cov=max(0.0,min(1.0,r-math.hypot(dx,dy)+0.5))
        else: cov=max(0.0,min(1.0,min(fx-x0,x1-fx,fy-x0,x1-fy)+0.5))
        row[x*4+3]=int(row[x*4+3]*cov)
def png(rows,w,h):
    data=b''.join(b'\x00'+bytes(r) for r in rows)
    ch=lambda t,b: struct.pack('>I',len(b))+t+b+struct.pack('>I',zlib.crc32(t+b)&0xffffffff)
    return b'\x89PNG\r\n\x1a\n'+ch(b'IHDR',struct.pack('>IIBBBBB',w,h,8,6,0,0,0))+ch(b'IDAT',zlib.compress(data,9))+ch(b'IEND',b'')
big=os.path.join(outdir,'master.png'); open(big,'wb').write(png(rows,w,h))
sizes=[256,128,64,48,32,24,16]; blobs=[]
for sz in sizes:
    f=os.path.join(outdir,f'icon-{sz}.png')
    subprocess.run(['sips','-z',str(sz),str(sz),big,'--out',f],check=True,capture_output=True)
    blobs.append(open(f,'rb').read())
hdr=struct.pack('<HHH',0,1,len(sizes)); off=6+16*len(sizes); ents=b''
for sz,b in zip(sizes,blobs):
    ents+=struct.pack('<BBBBHHII',sz%256,sz%256,0,0,1,32,len(b),off); off+=len(b)
open(os.path.join(outdir,'Studia.ico'),'wb').write(hdr+ents+b''.join(blobs))
print('ok')

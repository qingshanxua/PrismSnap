"""Independent synthetic interchange fixture, not an export from the reference app.

Build with:  python Tests/fixture_fsc.py
Optional:    python Tests/fixture_fsc.py <path-to-GUI/interchange>
"""
from pathlib import Path
import struct
import sys
import zlib

def png(width,height,pixel):
    def chunk(name,body):
        return struct.pack(">I",len(body))+name+body+struct.pack(">I",zlib.crc32(name+body))
    body=(b"\0"+bytes(pixel)*width)*height
    return (b"\x89PNG\r\n\x1a\n"+chunk(b"IHDR",struct.pack(">2I5B",width,height,8,6,0,0,0))+
            chunk(b"IDAT",zlib.compress(body,6))+chunk(b"IEND",b""))

def ints(*values):
    return struct.pack("<"+"i"*len(values),*values)

def text(value):
    label=value.encode("utf-16-le")
    font=struct.pack("<5i8B32s",-17,0,0,0,600,0,0,0,1,0,0,0,0,b"Segoe UI")
    return ints(len(label)//2)+label+b"\1"+font

def shape(kind):
    data=bytearray(156)
    x,y=12+((kind-1)%4)*142,24+((kind-1)//4)*95
    struct.pack_into("<5iB",data,0,kind-1,x,y,x+113,y+52,kind)
    struct.pack_into("<d3i",data,26,4.0,3,4,45)
    struct.pack_into("<iBii",data,89,0x739834,0,3,0)
    struct.pack_into("<iB",data,102,0xEFF6DD,1)
    struct.pack_into("<i",data,108,235)
    if kind==11:
        data+=ints(0xD8F3E4)+b"\0\1"
    data+=struct.pack("<BBii",0,int(kind==1),10,20)
    if kind==1: data+=bytes(18)
    if kind in (2,3):data+=bytes(67)
    if kind==4:data+=struct.pack("<dd",0,6.28318530718)
    if kind==5:data+=bytes(35)
    if kind in (6,11):data+=b"\0\0"+text("标注 Δ" if kind==6 else "18")+ints(0)
    if kind==7:data+=bytes(3)
    if kind==8:data+=ints(3,x,y,x+66,y+39,x+113,y+2)+bytes(37)
    if kind==9:data+=ints(x,y,x+52,y+42,x+99,y+21)
    if kind==10:data+=text("Test")+bytes(4*4)+ints(1)+bytes(280)+bytes(16+67)
    if kind==6:
        # Exercise nonempty auxiliary fields. This test text belongs only
        # to the synthetic fixture and should disappear on ordinary export.
        tag=b"PrismSynthetic-Note"
        body="映射检查 Ω".encode("utf-16-le")
        data[46:66]=ints(len(tag))+tag+ints(0,len(body)//2)+body+ints(0,0)
    return data

def sample():
    background=png(592,312,[251,253,255,255])
    table=ints(1,1)+png(18,12,[247,147,86,236])
    objects=ints(11)+b"".join(shape(i) for i in range(1,12))
    rest=struct.pack("<d",100.)+table+zlib.compress(objects,9)
    iev=b"IEVB"+ints(8+len(rest))+rest
    segment=ints(78326329,39473224,1,66,0,0,len(iev))
    return background+segment+iev+ints(len(background),74821635,58264927)

def ranges_sample():
    heading="Q4 · "
    accents="Review 😀"
    middle="\r\n"
    hint="复核 ABC"
    rest="   42"
    units=lambda s: len(s.encode("utf-16-le"))//2
    ids=[1]*units(heading)+[2]*units(accents)+[1]*units(middle)+[0]*units(hint)+[1]*units(rest)
    def face(n,name,size,flags,rgb,background=None):
        p=bytearray(280)
        struct.pack_into("<i256piB3xiibB",p,0,ids.count(n),name,-size,flags,
            rgb,0xFFFFFF if background is None else background,int(background is None),2)
        return bytes(p)
    styles=(face(0,b"Arial",22,14,0x3A43D1,0x7BE8FF)+face(1,b"Segoe UI",17,1,0x739834)+
            face(2,b"Calibri",35,1,0x6A7800))
    data=bytearray(shape(10)[:166])
    struct.pack_into("<5i",data,0,0,18,27,478,130)
    struct.pack_into("<i",data,108,255)
    data+=text(heading+accents+middle+hint+rest)+ints(*ids)+ints(3)+styles
    data+=struct.pack("<BBiiBBi",0,0,0,0,5,2,0)+bytes(67)
    background=png(592,312,[251,253,255,255])
    rest=struct.pack("<di",96.,0)+zlib.compress(ints(1)+data,9)
    iev=b"IEVB"+ints(8+len(rest))+rest
    return background+ints(78326329,39473224,1,66,0,0,len(iev))+iev+ints(len(background),74821635,58264927)

def check_retained(root,record):
    from io import BytesIO
    import hashlib,json
    from PIL import Image
    def require(test,msg):
        if not test:raise ValueError("edit packet: "+msg)
    def chunks(raw):
        require(raw[:8]==b"\x89PNG\r\n\x1a\n","PNG signature")
        at=8
        found=[]
        while True:
            n,kind=struct.unpack_from(">I4s",raw,at)
            body=raw[at+8:at+8+n]
            require(len(body)==n and zlib.crc32(kind+body)==struct.unpack_from(">I",raw,at+8+n)[0],"PNG CRC")
            if kind==b"psMK":found.append((at,n+12,body))
            at+=12+n
            if kind==b"IEND":break
        with Image.open(BytesIO(raw[:at])) as im:
            im.verify()
        with Image.open(BytesIO(raw[:at])) as im:
            rgba=im.convert("RGBA")
        return at,rgba,found
    with Image.open(root/"alpha-grid.png") as grid:
        require(grid.size==(256,2129) and all(abs(x-144)<.1 for x in grid.info["dpi"]),"grid resolution")
        pixels=grid.convert("RGBA").tobytes()
        expected=bytearray()
        for a in range(256):
            for p in range(256):
                b=min(p,a)
                rgba=[255,(255*(a-b)+a//2)//a,(255*b+a//2)//a,a] if a else [0]*4
                expected.extend(rgba)
        require(pixels==bytes(expected)*8+expected[:81*1024],"PNG straight alpha channel values")
    record("capture.retained.grid","按独立公式逐通道核对 545,024 个像素的 PNG 长图，包含首尾分块与透明边缘")
    standard=(root/"plain-objects.fsc").read_bytes()
    plain_end,base,_=chunks(standard)
    for name in ("plain-objects.fsc","attachment-clean.fscx","preview-layer.fsc","preview-layer.fscx","automatic.fsc","preview.fscx"):
        require(not chunks((root/name).read_bytes())[2],name+" default opt-out")
    record("capture.retained.off","独立确认普通副本、附件、自动保存、两种默认预览和伴随工程均无编辑扩展段")
    for name,title,ident in [("retained.fscx","九月 · 重点回访","initial"),("retained-edited.fsc","复查 · 可编辑","edited")]:
        raw=(root/name).read_bytes()
        end,bg,extra=chunks(raw)
        require(len(extra)==1,"expected one extension")
        start,total,packet=extra[0]
        require(start+total==end-12 and end==struct.unpack_from("<I",raw,len(raw)-12)[0],"PNG/IEVB positions")
        require(bg.size==base.size==(960,540) and bg.tobytes()==base.tobytes(),"base pixels")
        ordinary=raw[:start]+raw[start+total:-12]+struct.pack("<I",end-total)+raw[-8:]
        require(packet[:4]==b"PSE1" and hashlib.sha256(ordinary).digest()==packet[4:36],"binding")
        if ident=="initial":
            require(end-total==plain_end and standard==ordinary,"ordinary copy differs after removal")
            record("capture.retained.plain","剥离扩展段并恢复尾部的图层偏移后，与普通版 FSC 的每个字节完全相同")
        unpack=zlib.decompressobj()
        body=unpack.decompress(packet[36:],24*1024**2+1)
        require(unpack.eof and len(body)<=24*1024**2 and not unpack.unused_data,"compressed data boundary")
        n=struct.unpack_from("<I",body,0)[0]
        marks=json.loads(body[4:4+n])
        require([m["Kind"] for m in marks]=="arrow curved rect callout polyline step image image".split(),"object order")
        require(marks[1]["Text"]==title and marks[1]["Style"]["Arc"]==65 and marks[1]["Style"]["Outline"]==1,"curved text")
        require(marks[2]["Style"]["Rotation"]==2 and marks[2]["Line"]==2.5 and marks[2]["Style"]["Dash"]==1,"fractional stroke")
        require(marks[3]["Style"]["Shadow"] and marks[3]["Style"]["ShadowBlur"]==5,"callout")
        require(marks[4]["Style"]["Smooth"] and [(p["X"],p["Y"]) for p in marks[4]["Path"]]==[(350,321),(420,285),(499,302),(565,260)],"control points")
        require(marks[5]["Text"]=="3" and marks[7]["Style"]["Rotation"]==14,"badge and rotation")
        require(struct.unpack_from("<II",body,4+n)==(1,7),"extra raster index")
        size,disk,extensions=chunks(body[12+n:])
        require(not extensions and size+12+n==len(body) and disk.size==(54,54),"extra raster")
        require(disk.getextrema()[3]==(0,255) and sum(disk.getchannel("A").histogram()[1:255])>0,"translucency")
        record("capture.retained."+ident,"核对 "+name+" 的 PNG 校验和、指纹、压缩长度、八个参数对象、文字版本和变换前的半透明图片")
    with Image.open(root/"retained-before.png") as a,Image.open(root/"retained-after.png") as b:
        require(a.size==b.size==(960,540) and a.convert("RGBA").tobytes()==b.convert("RGBA").tobytes(),"render difference")
    record("capture.retained.rgba","独立解码保存前和重新打开后的画布，518,400 个 RGBA 像素逐一相等")

def read(root,record):
    from io import BytesIO
    from PIL import Image
    def require(assertion,message):
        if not assertion:raise ValueError(message)
    def check_png(stream):
        pose=stream.tell()
        require(stream.read(8)==b"\x89PNG\r\n\x1a\n","PNG signature")
        while True:
            length,tag=struct.unpack(">I4s",stream.read(8))
            payload=stream.read(length)
            require(zlib.crc32(tag+payload)==struct.unpack(">I",stream.read(4))[0],"PNG checksum")
            if tag==b"IEND":break
        image=Image.open(BytesIO(stream.getvalue()[pose:stream.tell()]))
        image.load()
        return image.convert("RGBA")
    names=[("宋体",134,"gbk"),("新細明體",136,"big5"),("ＭＳ ゴシック",128,"cp932"),("맑은 고딕",129,"cp949"),("Шрифт",204,"cp1251"),("Ζήτα",161,"cp1253"),("Café Sans",0,"cp1252"),("Segoe UI",1,"ascii"),("微軟正黑體",136,"big5")]
    outputs={"fonts.fscx":[6]*len(names),"vectors.fsc":[1,2,3,6,11,8],"edited.fscx":[1,2,6,11,8],"mixed.fscx":[1,2,3,6,11,8,5,5],
             "preview.fscx":[1,2,3,6,11,8],"automatic.fsc":[],"flat.fsc":[]}
    for name,expected in outputs.items():
        raw=(root/name).read_bytes()
        stream=BytesIO(raw)
        base=check_png(stream)
        require(base.size==(960,540),name+" size")
        jump,tail1,tail2=struct.unpack_from("<3I",raw,len(raw)-12)
        require(tail1==0x475B003 and tail2==0x3790D5F,name+" trailer")
        if not expected:
            require(jump==0 and stream.tell()==len(raw)-12,name+" flat size")
            record("capture."+name,"独立解码底图、PNG 校验和与单层工程尾标记")
            continue
        require(jump==stream.tell(),name+" offset")
        hdr=struct.unpack("<7I",stream.read(28))
        require(hdr[:4]==(0x4AB2A39,0x25A5048,1,66),name+" layer signature")
        require(hdr[-1]==len(raw)-12-stream.tell(),name+" IEV length")
        sign,length,scale,count=struct.unpack("<4sIdI",stream.read(20))
        require(sign==b"IEVB" and length==hdr[-1] and scale>0,name+" IEV header")
        bitmaps=[]
        for i in range(count):
            if struct.unpack("<i",stream.read(4))[0]>0:
                bitmaps.append(check_png(stream))
        if name=="mixed.fscx":
            require(len(bitmaps)==2 and bitmaps[-1].size==(86,44) and bitmaps[-1].getpixel((0,0))[3]==0,"picture array")
        packed=raw[stream.tell():-12]
        payload=BytesIO(zlib.decompress(packed))
        require(struct.unpack("<I",payload.read(4))[0]==len(expected),name+" object count")
        for i,kind in enumerate(expected):
            fixed=payload.read(156)
            ident,x,y,x2,y2,k=struct.unpack_from("<5iB",fixed)
            require(k==kind and ident==i,name+f" object {i}")
            if i==0 and name!="fonts.fscx":
                require((x,y,x2,y2)==(525,120,635,240),"arrow coordinates")
                require(fixed[89:92]==bytes((0xed,0x49,0x3e)),"stroke color")
            if kind==11:payload.read(6)
            cap=payload.read(10)
            if kind==1:require(cap[1]!=0,"arrowhead")
            if kind in (6,11):
                payload.read(2)
                n=struct.unpack("<I",payload.read(4))[0]
                msg=payload.read(n*2).decode("utf-16-le")
                require(msg==(f"图层 Ω {i+1}" if name=="fonts.fscx" else "7" if kind==11 else "第二版　Ω 42" if name=="edited.fscx" else "同比  +18.4%"),"text body "+msg)
                require(payload.read(1)==b"\1","font present")
                font=payload.read(60)
                require(struct.unpack_from("<i",font)[0]==-26,"LOGFONT height")
                if name=="fonts.fscx":
                    face,charset,codec=names[i]
                    require(font[23]==charset and font[28:].split(b"\0")[0].decode(codec)==face,"face "+str(i)+" charset "+str(font[23]))
                    require(tuple(font[20:23])==(i%3==0,i%4==0,i%5==0) and struct.unpack_from("<i",font,16)[0]==(400 if i%2 else 700),"LOGFONT flags")
                require(payload.read(4)==bytes(4),"rich text count")
            elif kind==8:
                n=struct.unpack("<I",payload.read(4))[0]
                require(n==4 and struct.unpack("<2i",payload.read(8))==(362,383),"vertex list")
                payload.read((n-1)*8+37)
            else:payload.read({1:18,2:67,3:67,5:35}[kind])
        require(not payload.read(1),name+" extra payload")
        record("capture."+name,"独立读取九个文字图层，比较多字节字体名、字符集、四种修饰和 UTF-16 正文" if name=="fonts.fscx" else f"Python 独立解码 {len(expected)} 个对象，核对类型、字段值和分段边界")
    check_retained(root,record)
    if (root/"independent.fsc").is_file():
        require((root/"independent.fsc").read_bytes()==sample(),"independent source changed")
        with Image.open(root/"independent.png") as result:
            require(result.size==(592,312) and result.convert("RGB").getpixel((65,145))!=(251,253,255),"decoded embedded layer not rendered")
        record("capture.input","独立样本重新生成后字节一致，核对编辑器输出的图层落点")
        with Image.open(root/"native-reread.png") as reopened, Image.open(root/"independent.png") as given:
            require(reopened.size==given.size and reopened.convert("RGBA").tobytes()==given.convert("RGBA").tobytes(),"source appearance")
        record("capture.source.png","合成工程与其 IEVB 副本通过棱镜渲染后，184,704 个 RGBA 像素独立检查相符")
        def packet(name):
            data=(root/name).read_bytes()
            stream=BytesIO(data)
            bg=check_png(stream)
            require(bg.size==(592,312) and bg.getpixel((45,101))==(251,253,255,255),"fixture background")
            at,t1,t2=struct.unpack_from("<3I",data,len(data)-12)
            require(at==stream.tell() and (t1,t2)==(74821635,58264927),"fixture trailer "+name)
            layer=struct.unpack("<7I",stream.read(28))
            head,length,scale,n=struct.unpack("<4sIdI",stream.read(20))
            require(layer[:4]==(78326329,39473224,1,66) and head==b"IEVB" and length==layer[-1]==len(data)-12-at-28,"version and length")
            pictures=[]
            for j in range(n):
                copies=struct.unpack("<i",stream.read(4))[0]
                img=check_png(stream)
                if img.size==(18,12):
                    require(img.tobytes()==bytes((247,147,86,236))*216,"transparent source picture "+name)
                pictures.append((copies,img.size))
            return zlib.decompress(data[stream.tell():-12]),pictures
        require((root/"ranges.fsc").read_bytes()==ranges_sample(),"mixed text fixture")
        original,pics=packet("ranges.fsc")
        require(len(pics)==0 and packet("ranges-kept.fscx")== (original,[]),"source range bytes")
        record("capture.source.rangeKeep",f"保留分段文字输入的全部 {len(original)} 个标注流字节，含样式表中的非顺序索引")
        with Image.open(root/"ranges-before.png") as first,Image.open(root/"ranges-after.png") as second:
            first=first.convert("RGB")
            second=second.convert("RGB")
            xy=[(x,y) for y in range(312) for x in range(592) if first.getpixel((x,y))!=second.getpixel((x,y))]
            yellow=(255,232,123)
            purple=(85,80,202)
            old=list(first.getdata())
            new=list(second.getdata())
            require(len(xy)>500 and min(y for x,y in xy)>60 and min(x for x,y in xy)>85,"unrelated glyph changes")
            require(old.count(yellow)>new.count(yellow)>200 and new.count(purple)>50 and old.count(purple)==0,"highlight and ink")
            record("capture.source.rangePaint",f"比较 184,704 个像素，仅选区附近 {len(xy)} 个像素有变化。中文底色保留，ABC 文字变紫。")
        def verify_rich(name,edited,frame=False):
            stream,images=packet(name)
            require(not images and stream[:8]==ints(1,0) and stream[24]==10,"standalone text, no picture "+name)
            r=BytesIO(stream[4:])
            def signed():
                return struct.unpack("<i",r.read(4))[0]
            r.seek(166)
            units=signed()
            textdata=r.read(2*units).decode("utf-16-le")
            require(textdata=="Q4 · Review 😀"+("\n" if edited else "\r\n")+"复核 ABC   42","new text")
            require(r.read(1)==b"\1","font present")
            font=r.read(60)
            require(font[28:36]==b"Segoe UI" and struct.unpack_from("<i",font)[0]==-17,"font header")
            idx=[signed() for _ in range(units)]
            target=[0]*5+[1]*9+[0]*(1 if edited else 2)+[2]*(3 if edited else 6)+([3]*3 if edited else [])+[0]*5
            require(idx==target,"UTF-16 style ordinal")
            align=1 if frame else 2
            expected=[(b"Segoe UI",-17,1,0x739834,0xffffff,1),(b"Calibri",-35,1,0x6a7800,0xffffff,1),
                (b"Arial",-22,14,0x3a43d1,0x7be8ff,0)]
            if edited:expected.append((b"Arial",-22,14,0xca5055,0xffffff,1))
            require(signed()==len(expected),"style count")
            for i,row in enumerate(expected):
                entry=r.read(280)
                require(struct.unpack("<i256piB3xiiBB2x",entry)==(idx.count(i),*row,align),"font properties "+str(i)+" "+name)
            tail=struct.unpack("<BBiiBBi",r.read(16))
            require(tail==(0,0,0,0x483d29 if frame else 0x739834,0 if frame else 5,align,0),"rich text alignment and border")
            require(len(r.read())==67,"known rich text end")
            record("capture.source.native"+("Box" if frame else "Edit" if edited else "UI"),
                f"{name} 独立重算 {units} 个字符单元的下标、引用计数、{len(expected)} 项样式表、对齐与边框字段")
        verify_rich("ranges-ui.fsc",False)
        verify_rich("ranges-rebuilt.fscx",True)
        verify_rich("ranges-frame.fsc",True,True)
        with Image.open(root/"ranges-after.png") as out,Image.open(root/"ranges-rebuilt.png") as reread:
            require(out.size==reread.size==(592,312) and out.convert("RGBA").tobytes()==reread.convert("RGBA").tobytes(),"rich text rebuild")
        record("capture.source.nativePixels","不带棱镜编辑信息的分段文字层由本程序往返后，184,704 个 RGBA 像素与修改后的一致")
        def translated(k,dx=0,dy=0,seq=None,slot=None):
            rec=shape(k)
            if seq is not None:
                struct.pack_into("<I",rec,0,seq)
            if slot is not None:
                require(k==5,"image record")
                struct.pack_into("<I",rec,166,slot)
            offsets=[4,12]
            if k==8:offsets.extend((170,178,186))
            if k==9:offsets.extend((166,174,182))
            for pos in offsets:
                x,y=struct.unpack_from("<ii",rec,pos)
                struct.pack_into("<ii",rec,pos,x+dx,y+dy)
            return rec
        baseline=ints(11)+b"".join(shape(k) for k in range(1,12))
        for tag,name in [("plain","native-roundtrip.fscx"),("ui","native-ui.fscx")]:
            records,pictures=packet(name)
            require(records==baseline and pictures==[(1,(18,12))],name+" retained fields")
            record("capture.source."+tag,f"{name} 独立解压，{len(records):,} 字节标注流逐字节一致，11 种对象和图片索引已比对")
        for clean in ("native-clean.fsc","native-local.fscx"):
            raw,_=packet(clean)
            require(b"PrismSynthetic-Note" not in raw and "映射检查 Ω".encode("utf-16-le") not in raw,"unexpected source comments "+clean)
        require(b"PrismSynthetic-Note" in baseline and "映射检查 Ω".encode("utf-16-le") in baseline,"fixture comment")
        record("capture.source.fields","两个非空辅助字段仅随明确要求沿用原始记录的副本写出，普通副本和棱镜编辑信息均已剔除。216 个半透明图片像素逐通道一致。")
        records,pictures=packet("native-moved.fscx")
        want=ints(11)+b"".join(translated(k,k,-k-1) for k in range(1,12))
        require(records==want,"independent translation mismatch")
        record("capture.source.move","分别平移 11 个标注，按记录类型单独推算所有坐标及折线顶点。整个解压对象流一致。")
        records,pictures=packet("native-restyled.fscx")
        def restyle(k):
            raw=translated(k,-2,9) if k==2 else shape(k)
            struct.pack_into("<Bdiii",raw,25,1,2.,-3,6,56)
            pos=46
            for unit in (1,2,2,1,2):
                count,=struct.unpack_from("<i",raw,pos)
                pos+=4+count*unit
            extra=pos-66
            struct.pack_into("<i",raw,extra+108,132+k)
            if k==2:
                struct.pack_into("<IBI",raw,89,0x243fda,3,7)
                struct.pack_into("<IB",raw,102,0x98cfff,0)
            if k==6:
                struct.pack_into("<I",raw,extra+89,0x8f3438)
                face=extra+173+len("标注 Δ".encode("utf-16-le"))
                struct.pack_into("<i",raw,face,-19)
                struct.pack_into("<iBBB",raw,face+16,400,1,1,1)
                struct.pack_into("<32s",raw,face+28,b"Arial")
            if k==11:struct.pack_into("<i",raw,156,0x9fb929)
            return raw
        target=ints(11)+b"".join(restyle(k) for k in range(1,12))
        require(records==target and pictures==[(1,(18,12))],"style edit "+str([(i,x,y) for i,(x,y) in enumerate(zip(target,records)) if x!=y][:5]))
        record("capture.source.paint",f"重算整份 {len(target):,} 字节对象流，11 层阴影与透明度、步骤底色、矩形颜色线型和字体、批注等字段均相符")
        with Image.open(root/"restyled.png") as render,Image.open(root/"restyled-back.png") as after:
            require(render.size==after.size==(592,312) and render.convert("RGBA").tobytes()==after.convert("RGBA").tobytes(),"restyled image")
        record("capture.source.rerender","重开兼容副本后核对 184,704 个像素及其透明通道，与本软件导出前一致")
        records,pictures=packet("native-edited.fsc")
        left=ints(11)+b"".join(shape(k) for k in range(1,10))
        require(records.startswith(left) and records.endswith(shape(11)),"unedited objects")
        text_body=records[len(left):-len(shape(11))]
        require(text_body[20]==6 and text_body[172:172+len("更新 Δ 甲".encode("utf-16-le"))]=="更新 Δ 甲".encode("utf-16-le"),"new text")
        record("capture.source.edited","UTF-16 改字后，文字内容与类型正确，其余十条记录全部与输入一致")
        records,pictures=packet("native-sorted.fsc")
        require(pictures in ([(1,(13,7)),(2,(18,12))],[(1,(13,7)),(1,(18,12)),(1,(18,12))]),"picture references")
        require(records[:4]==ints(12) and records[4+20]==5 and struct.unpack_from("<I",records,4+166)==(0,),"inserted image")
        target=bytearray()
        for i,k in enumerate((11,10,9,8,7,6,5,4,2,1),1):
            target+=translated(k,seq=i,slot=1 if k==5 else None)
        target+=translated(5,21,10,11,len(pictures)-1)
        require(records[4+201:]==target,"moved, copied and renumbered objects")
        record("capture.source.reorder","倒序、插入和删除后逐项重算 12 个对象号，检查复制对象位移与三处图片引用")

if __name__=="__main__":
    if len(sys.argv)==1:
        out=Path(__file__).resolve().parent/"fixtures"/"independent.fsc"
        out.parent.mkdir(exist_ok=True)
        out.write_bytes(sample())
        out.with_name("ranges.fsc").write_bytes(ranges_sample())
        print("Generated synthetic 11-object sample",out.name,out.stat().st_size)
    else:read(Path(sys.argv[1]),print)

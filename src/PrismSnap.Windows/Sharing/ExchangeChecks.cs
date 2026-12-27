using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
namespace PrismSnap;

internal static class ExchangeChecks
{
    internal static async Task Run(string folder)
    {
        Directory.CreateDirectory(folder);
        void Proof(bool condition,string key,string note)
        {
            File.AppendAllText(Path.Combine(folder,"exchange.tsv"),$"share.{key}\t{(condition?"PASS":"FAIL")}\t{note}\n");
            if(!condition)throw new InvalidDataException(key+" "+note);
        }
        var fixture=CodecChecks.Fixture();
        var data=Images.Bytes(fixture);
        var indexed=Artboard.Reduce(fixture,256,true);
        Proof(indexed.PixelWidth==fixture.PixelWidth,"palette","剪贴板与 Office 专用调色板保留像素尺寸");
        string xml=Send.NotePage("local-test-page",data);
        var node=XElement.Parse(xml);
        Proof(node.Name.LocalName=="Page"&&node.Attribute("ID")!.Value=="local-test-page"&&
            Convert.FromBase64String(node.Descendants().Single(n=>n.Name.LocalName=="Data").Value).SequenceEqual(data),
            "note","离线解析 OneNote 页面 XML，图片字节无误");
        File.WriteAllText(Path.Combine(folder,"note.xml"),xml);
        var names=new[]{("png",data),("pdf",Images.Bytes(fixture,"pdf")),("webp",ImageCodec.Encode(fixture,"webp",new())),("mp4",new byte[187249])};
        foreach(var (type,bytes) in names){
            if(type=="mp4")new Random(6).NextBytes(bytes);
            var filename=MessageDraft.ValidName("截图示例 08",type);
            using var msg=new MemoryStream();
            using var payload=new MemoryStream(bytes);
            MessageDraft.Write(msg,"附件测试 • 2026","这是本机离线样例。",filename,payload);
            var text=Encoding.ASCII.GetString(msg.ToArray());
            var encoded=text.Split("Content-Transfer-Encoding: base64\r\n\r\n").Last().Split("\r\n--").First();
            Proof(text.StartsWith("X-Unsent: 1\r\n")&&text.Contains("UTF-8''"+Uri.EscapeDataString(filename))&&!text.Contains("\r\nTo:")&&
                Convert.FromBase64String(encoded).SequenceEqual(bytes),"draft."+type,$"邮件草稿 {type} 附件原始数据 {bytes.Length} 字节，逐字节相等");
            if(type!="mp4"){
                File.WriteAllBytes(Path.Combine(folder,"draft-"+type+".eml"),msg.ToArray());
                File.WriteAllBytes(Path.Combine(folder,"attachment."+type),bytes);
            }
        }
        var profile=new ServerProfile("localhost",21,"/示例/完整 测试/",true,true,"https://example.invalid/media/",true);
        Proof(FtpTransfer.Link(profile,"图片 01.png")!.AbsoluteUri.EndsWith(Uri.EscapeDataString("图片 01.png")),"link","生成正确转义的分享地址");
        string? url=null,preview=null;
        var optLink=profile with{Keep=true,ViewUrl=true};
        var backup=Path.Combine(folder,"local-copy");Directory.CreateDirectory(backup);
        var rawName="图片 #01.png";
        string? Result()=>NetworkExport.AfterTransfer(optLink,backup,rawName,data,x=>url=x,x=>preview=x);
        string? first=Result();var next=Result();
        Proof(first==Path.Combine(backup,rawName)&&next==Path.Combine(backup,"图片 #01_1.png")&&
            File.ReadAllBytes(first).SequenceEqual(data)&&File.ReadAllBytes(next).SequenceEqual(data),"backup","连续保存两次副本，文件名自动避让且图片字节均一致");
        Proof(url==preview&&url=="https://example.invalid/media/"+Uri.EscapeDataString(rawName),"post","复制与打开网址请求一致，中文、空格与井号正确转义，未启动浏览器");
        url=preview=null;
        var skipped=NetworkExport.AfterTransfer(profile with{CopyUrl=false},backup,rawName,data,x=>url=x,x=>preview=x);
        Proof(skipped==null&&url==null&&preview==null&&Directory.GetFiles(backup).Length==2,"noPost","关闭三项操作不再创建文件、复制或请求浏览");
        bool valid=false;
        try{FtpTransfer.Parts(profile with{Folder="../target"});}catch(ArgumentException){valid=true;}
        Proof(valid,"parent","拒绝相对路径越级");
        await Task.Run(async()=>{
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(35));
            foreach(bool passive in new[]{true,false}){
                using var local=new FileTransferTestServer(timeout.Token);
                var job=local.Start();
                try{
                    var opt=new ServerProfile("127.0.0.1",local.Port,"/samples",false,passive,CreateFolders:true);
                    var identity=new NetworkCredential("anonymous","unit-test");
                    await FtpTransfer.Run(opt with{Folder="/"},identity,null,null,timeout.Token);
                    await FtpTransfer.Run(opt,identity,data,"capture.png",timeout.Token);
                    Proof(local.Received!=null&&local.Received.SequenceEqual(data),"ftp."+passive,
                        (passive?"被动":"主动")+" 模式，127.0.0.1 接收并核对完整文件 "+data.Length+" 字节");
                    Proof(local.Created,"ftp.mkdir."+passive,"目标目录缺失，自动建立再上传");
                }finally{local.Dispose();await job;}
            }
            using var wait=new CancellationTokenSource(TimeSpan.FromMilliseconds(280));
            using var stall=new FileTransferTestServer(timeout.Token,true);
            var pending=stall.Start();bool cancelled=false;
            try{await FtpTransfer.Run(new("127.0.0.1",stall.Port,Tls:false),new("anonymous","unit-test"),null,null,wait.Token);}
            catch(OperationCanceledException){cancelled=true;}
            finally{stall.Dispose();await pending;}
            Proof(cancelled,"abort","中止等待响应的回环连接");
        });
    }
}

// Minimal isolated fixture for the FTP client's file/list/create/cancel integration tests.
// It never reads any local file and only accepts loopback connections.
internal sealed class FileTransferTestServer : IDisposable
{
    readonly TcpListener control=new(IPAddress.Loopback,0);
    readonly CancellationTokenSource stop;
    readonly bool stall;
    internal bool Created{get;private set;}
    internal byte[]? Received{get;private set;}
    internal int Port=>((IPEndPoint)control.LocalEndpoint).Port;
    public FileTransferTestServer(CancellationToken token,bool stalled=false)
    {
        stall=stalled;stop=CancellationTokenSource.CreateLinkedTokenSource(token);control.Start();
    }
    public async Task Start()
    {
        try{
            while(!stop.IsCancellationRequested){
                using var conn=await control.AcceptTcpClientAsync(stop.Token);
                if(stall){await Task.Delay(Timeout.Infinite,stop.Token);continue;}
                await Connection(conn);
            }
        }catch(Exception ex)when(stop.IsCancellationRequested&&ex is OperationCanceledException or ObjectDisposedException or SocketException or IOException){}
    }
    async Task Connection(TcpClient conn)
    {
        using var stream=conn.GetStream();
        using var reader=new StreamReader(stream,new UTF8Encoding(false));
        using var writer=new StreamWriter(stream,new UTF8Encoding(false)){AutoFlush=true,NewLine="\r\n"};
        await writer.WriteLineAsync("220 local file test");
        TcpListener? passive=null;
        int active=0;
        try{
            while(await reader.ReadLineAsync(stop.Token) is string line){
                var command=line.Split(' ',2);string arg=command.Length>1?command[1]:"";
                string answer="200 OK";
                switch(command[0]){
                    case "USER":answer="331 Password";break;
                    case "PASS":answer="230 OK";break;
                    case "PWD":answer="257 \"/\"";break;
                    case "CWD":answer=arg.Contains("samples")&&!Created?"550 Missing":"250 OK";break;
                    case "MKD":Created=true;answer="257 Created";break;
                    case "QUIT":await writer.WriteLineAsync("221 End");return;
                    case "PORT":
                        var parts=arg.Split(',').Select(int.Parse).ToArray();
                        if(parts.Length!=6||parts[0]!=127||parts[1]!=0||parts[2]!=0||parts[3]!=1)throw new InvalidDataException("loopback required");
                        active=parts[4]*256+parts[5];
                        if(active<1024||active>65535)throw new InvalidDataException("port");
                        break;
                    case "PASV":case "EPSV":
                        passive?.Stop();passive=new(IPAddress.Loopback,0);passive.Start();
                        int port=((IPEndPoint)passive.LocalEndpoint).Port;
                        answer=command[0]=="PASV"?$"227 Entering Passive Mode (127,0,0,1,{port/256},{port%256})":$"229 (|||{port}|)";
                        break;
                    case "NLST":case "LIST":case "STOR":
                        if(!Created&&arg.Contains("samples")){answer="550 Missing";break;}
                        await writer.WriteLineAsync("150 Data");
                        using(var socket=passive==null?new TcpClient():await passive.AcceptTcpClientAsync(stop.Token)){
                            if(passive==null)await socket.ConnectAsync(IPAddress.Loopback,active,stop.Token);
                            await using var channel=socket.GetStream();
                            if(command[0]=="STOR"){
                                using var buf=new MemoryStream();byte[] chunk=new byte[8192];
                                while(true){
                                    int n=await channel.ReadAsync(chunk,stop.Token);if(n==0)break;
                                    if(buf.Length+n>2000000)throw new InvalidDataException("test input too large");
                                    buf.Write(chunk,0,n);
                                }
                                Received=buf.ToArray();
                            }else await channel.WriteAsync(Encoding.ASCII.GetBytes("local-test\r\n"),stop.Token);
                        }
                        answer="226 Complete";break;
                }
                await writer.WriteLineAsync(answer);
            }
        }finally{passive?.Stop();}
    }
    public void Dispose(){if(!stop.IsCancellationRequested)stop.Cancel();control.Stop();}
}
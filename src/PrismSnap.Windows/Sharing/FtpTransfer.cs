using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace PrismSnap;
internal sealed record ServerProfile(string Host="",int Port=21,string Folder="/",bool Tls=true,bool Passive=true,
    string PublicUrl="",bool CopyUrl=false,bool ViewUrl=false,bool Keep=false,bool CreateFolders=false);
internal sealed partial class Preferences
{
    public ServerProfile Server{get;set;}=new();
}
internal static partial class FtpTransfer
{
    internal static string[] Parts(ServerProfile site)
    {
        if(site.Port<1||site.Port>65535||Uri.CheckHostName(site.Host)==UriHostNameType.Unknown||site.Host.Contains('@')||
            site.Host.Contains('/')||site.Host.Contains('\\')||site.Host.Any(char.IsWhiteSpace))
            throw new ArgumentException("请输入服务器域名或 IP 地址和有效端口。");
        var segments=site.Folder.Split('/',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        if(segments.Any(s=>s is "." or ".."||s.Contains('\\')||s.Any(char.IsControl)))
            throw new ArgumentException("远程文件夹含有路径跳转或控制字符。");
        return segments;
    }
    internal static Uri? Link(ServerProfile site,string file)
    {
        if(!site.CopyUrl&&!site.ViewUrl)return null;
        if(!Uri.TryCreate(site.PublicUrl.Trim().TrimEnd('/')+"/",UriKind.Absolute,out var prefix)||
           prefix.Scheme is not ("http" or "https")||prefix.UserInfo!=""||prefix.Query!=""||prefix.Fragment!="")
            throw new ArgumentException("请填写不含账号、参数和片段的 http 或 https 网址前缀。");
        return new Uri(prefix,Uri.EscapeDataString(file));
    }
    internal static Uri Address(ServerProfile site,int depth,string? file=null)
    {
        var segments=Parts(site);
        if(file!=null&&(file.Length==0||Path.GetFileName(file)!=file||file.Any(char.IsControl)||file is "." or ".."||file.Contains('/')))
            throw new ArgumentException("远程文件名无效。");
        var root=new UriBuilder(Uri.UriSchemeFtp,site.Host,site.Port).Uri;
        var path=string.Concat(segments.Take(depth).Select(s=>Uri.EscapeDataString(s)+"/"))+(file==null?"":Uri.EscapeDataString(file));
        return new Uri(root,path);
    }
    // Only the separately compiled loopback fixture supplies a private trust store.
    static partial void ConfigureFixture(SslClientAuthenticationOptions options);
    static async Task<SslStream> Encrypt(Stream socket,string host,CancellationToken token,SslProtocols? negotiated=null)
    {
        var options=new SslClientAuthenticationOptions{TargetHost=host,AllowTlsResume=negotiated!=null,EnabledSslProtocols=negotiated??(SslProtocols.Tls12|SslProtocols.Tls13)};
        ConfigureFixture(options);
        var secure=new SslStream(socket,true);
        try{await secure.AuthenticateAsClientAsync(options,token).ConfigureAwait(false);return secure;}
        catch{secure.Dispose();throw;}
    }
    readonly record struct Response(int Code,string Text)
    {
        internal void Expect(string stage,params int[] expected)
        {
            if(!expected.Contains(Code))throw new IOException(stage+"失败，服务器响应码 "+Code+"。");
        }
    }
    // Read a bounded RFC 959 reply without echoing server text, user names or passwords to logs.
    sealed class Control(Stream socket,CancellationToken token)
    {
        internal Stream Transport=socket;
        readonly byte[] buffer=new byte[4096];int index,length;
        async Task<string> Line()
        {
            using var bytes=new MemoryStream();
            while(true){
                if(index>=length){
                    index=0;length=await Transport.ReadAsync(buffer,token).ConfigureAwait(false);
                    if(length==0)throw new EndOfStreamException("FTP 控制连接提前关闭。");
                }
                int end=Array.IndexOf(buffer,(byte)10,index,length-index);
                int count=(end<0?length:end)-index;bytes.Write(buffer,index,count);index+=count;
                if(bytes.Length>8192)throw new InvalidDataException("FTP 应答行过长。");
                if(end>=0){index++;return Encoding.UTF8.GetString(bytes.GetBuffer(),0,(int)bytes.Length).TrimEnd('\r');}
            }
        }
        internal async Task<Response> Reply()
        {
            var text=await Line().ConfigureAwait(false);
            if(text.Length<3||!int.TryParse(text[..3],NumberStyles.None,CultureInfo.InvariantCulture,out int code)||code is <100 or >599)
                throw new InvalidDataException("FTP 服务器应答格式错误。");
            if(text.Length>3&&text[3]=='-'){
                string stop=text[..3]+" ";
                for(int n=0;n<128;n++){
                    text=await Line().ConfigureAwait(false);if(text.StartsWith(stop,StringComparison.Ordinal))return new(code,text);
                }
                throw new InvalidDataException("FTP 多行应答没有结束符。");
            }
            return new(code,text);
        }
        internal async Task<Response> Send(string text)
        {
            if(text.Any(char.IsControl)||text.Length>2048)throw new ArgumentException("输入包含控制字符或过长。");
            await Transport.WriteAsync(Encoding.UTF8.GetBytes(text+"\r\n"),token).ConfigureAwait(false);
            return await Reply().ConfigureAwait(false);
        }
        internal async Task<int> DataPort(bool ipv4)
        {
            var result=await Send("EPSV").ConfigureAwait(false);
            if(result.Code==229){
                var m=Regex.Match(result.Text,@"\((.)(?:\1){2}([0-9]{1,5})\1\)");
                if(!m.Success||!int.TryParse(m.Groups[2].Value,out var port)||port is <=0 or >65535)throw new InvalidDataException("被动端口无效。");
                return port;
            }
            if(!ipv4)throw new IOException("该服务器没有启用 IPv6 扩展被动模式。");
            result=await Send("PASV").ConfigureAwait(false);result.Expect("被动连接",227);
            var parts=Regex.Match(result.Text,@"(?:[0-9]{1,3},){4}([0-9]{1,3}),([0-9]{1,3})(?![0-9])");
            if(!parts.Success||!byte.TryParse(parts.Groups[1].Value,out var high)||!byte.TryParse(parts.Groups[2].Value,out var low)||high+low==0)
                throw new InvalidDataException("FTP 被动模式应答格式错误。");
            return high*256+low;
        }
    }
    static IPAddress Normalize(IPAddress ip)=>ip.IsIPv4MappedToIPv6?ip.MapToIPv4():ip;
    internal static async Task Run(ServerProfile site,NetworkCredential credential,byte[]? data,string? name,CancellationToken token,IProgress<double>? progress=null)
    {
        token.ThrowIfCancellationRequested();var parts=Parts(site);
        if(data!=null)_=Address(site,parts.Length,name??throw new ArgumentException("请填写文件名。"));
        if(credential.UserName.Any(char.IsControl)||credential.Password.Any(char.IsControl))throw new ArgumentException("登录信息含控制字符。");
        string host=site.Host.Trim('[',']');
        using var control=new TcpClient{NoDelay=true};
        using var timer=CancellationTokenSource.CreateLinkedTokenSource(token);
        timer.CancelAfter(TimeSpan.FromMinutes(3));token=timer.Token;
        await control.ConnectAsync(host,site.Port,token).ConfigureAwait(false);
        var peer=Normalize(((IPEndPoint)control.Client.RemoteEndPoint!).Address);
        var local=Normalize(((IPEndPoint)control.Client.LocalEndPoint!).Address);
        bool v4=peer.AddressFamily==AddressFamily.InterNetwork;
        var exchange=new Control(control.GetStream(),token);
        var welcome=await exchange.Reply().ConfigureAwait(false);if(welcome.Code==120)welcome=await exchange.Reply().ConfigureAwait(false);
        welcome.Expect("连接",220);
        if(site.Tls)(await exchange.Send("AUTH TLS").ConfigureAwait(false)).Expect("显式 TLS 升级",234);
        using var tls=site.Tls?await Encrypt(exchange.Transport,host,token).ConfigureAwait(false):null;
        if(tls!=null)exchange.Transport=tls;
        var user=await exchange.Send("USER "+(credential.UserName.Length==0?"anonymous":credential.UserName)).ConfigureAwait(false);
        if(user.Code==331)(await exchange.Send("PASS "+credential.Password).ConfigureAwait(false)).Expect("登录",230,202);
        else user.Expect("登录",230);
        if(tls!=null){
            (await exchange.Send("PBSZ 0").ConfigureAwait(false)).Expect("数据协商",200);
            (await exchange.Send("PROT P").ConfigureAwait(false)).Expect("数据加密",200);
        }
        await exchange.Send("OPTS UTF8 ON").ConfigureAwait(false);
        (await exchange.Send("TYPE I").ConfigureAwait(false)).Expect("二进制模式",200);
        foreach(var part in parts){
            var cwd=await exchange.Send("CWD "+part).ConfigureAwait(false);
            if(cwd.Code==550&&site.CreateFolders&&data!=null){
                var made=await exchange.Send("MKD "+part).ConfigureAwait(false);
                made.Expect("创建文件夹",257,250,550);cwd=await exchange.Send("CWD "+part).ConfigureAwait(false);
            }
            cwd.Expect("进入远程文件夹",250);
        }
        using var active=site.Passive?null:new TcpListener(local,0);
        using var passive=site.Passive?new TcpClient(peer.AddressFamily):null;
        if(passive!=null){
            // Always use the control connection's peer, including for servers behind NAT.
            int port=await exchange.DataPort(v4).ConfigureAwait(false);
            await passive.ConnectAsync(peer,port,token).ConfigureAwait(false);
        }else{
            active!.Start(1);int port=((IPEndPoint)active.LocalEndpoint).Port;
            var address=v4?$"PORT {local.ToString().Replace('.',',')},{port/256},{port%256}":$"EPRT |2|{local}|{port}|";
            (await exchange.Send(address).ConfigureAwait(false)).Expect("主动模式",200);
        }
        var request=await exchange.Send(data==null?"NLST":"STOR "+name).ConfigureAwait(false);
        if(data==null&&request.Code==226)return;
        request.Expect("打开文件通道",150,125);
        using(var client=passive??await active!.AcceptTcpClientAsync(token).ConfigureAwait(false)){
            if(!Normalize(((IPEndPoint)client.Client.RemoteEndPoint!).Address).Equals(peer))throw new IOException("数据通道与控制通道主机不同。");
            var clear=client.GetStream();
            using var encrypted=site.Tls?await Encrypt(clear,host,token,tls!.SslProtocol).ConfigureAwait(false):null;
            Stream channel=encrypted??(Stream)clear;
            if(data!=null){
                for(int i=0;i<data.Length;i+=65536){
                    int length=Math.Min(65536,data.Length-i);
                    await channel.WriteAsync(data.AsMemory(i,length),token).ConfigureAwait(false);
                    progress?.Report((i+length)/(double)data.Length);
                }
                await channel.FlushAsync(token).ConfigureAwait(false);
                if(encrypted!=null)await encrypted.ShutdownAsync().WaitAsync(token).ConfigureAwait(false);
                client.Client.Shutdown(SocketShutdown.Send);
                if(encrypted!=null){
                    // Receive any remaining TLS 1.3 session tickets and the peer's close notification.
                    using var drain=CancellationTokenSource.CreateLinkedTokenSource(token);drain.CancelAfter(2000);
                    try{await channel.CopyToAsync(Stream.Null,drain.Token).ConfigureAwait(false);}
                    catch(OperationCanceledException)when(!token.IsCancellationRequested){}
                    catch(IOException){/* The final transfer status must still arrive on the control connection. */}
                }
            }else await channel.CopyToAsync(Stream.Null,token).ConfigureAwait(false);
        }
        (await exchange.Reply().ConfigureAwait(false)).Expect(data==null?"读取目录":"上传",226,250);
        // Once 226 is received a late close by the server must not trigger another upload.
        timer.CancelAfter(TimeSpan.FromSeconds(2));
        try{await exchange.Send("QUIT").ConfigureAwait(false);}
        catch(Exception ex)when(ex is IOException or SocketException or OperationCanceledException){}
    }
}

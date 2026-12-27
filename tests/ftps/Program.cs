using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using PrismSnap;

// This is a separate console process. No trust settings are changed on the machine.
// Both listeners are loopback-only. Data, server identity and trust anchor exist only in memory.
static class Fixture
{
    static void Assert(bool success,string id,string detail){
        File.AppendAllText("ftps.tsv",$"tls.{id}\t{(success?"PASS":"FAIL")}\t{detail}\n");
        Console.WriteLine((success?"PASS ":"FAIL ")+id+" "+detail);
        if(!success)throw new InvalidDataException(id);
    }
    sealed class Listener : IDisposable
    {
        internal int Port=>((IPEndPoint)server.LocalEndpoint).Port;
        readonly TcpListener server=new(IPAddress.Loopback,0);
        internal bool Upgraded,Secured,Login,Private;
        internal SslProtocols Actual;
        internal byte[]? Bytes;
        readonly SslProtocols protocol;
        internal Listener(SslProtocols value){protocol=value;server.Start();}
        internal async Task Handle(X509Certificate2 certificate,CancellationToken token)
        {
            using var socket=await server.AcceptTcpClientAsync(token);
            using var tcp=socket.GetStream();
            var encoding=new UTF8Encoding(false);
            async Task Reply(Stream s,string text)=>await s.WriteAsync(encoding.GetBytes(text+"\r\n"),token);
            await Reply(tcp,"220 loopback");
            using var greeting=new StreamReader(tcp,encoding,false,1024,true);
            if(await greeting.ReadLineAsync(token)!="AUTH TLS")return;
            Upgraded=true;await Reply(tcp,"234 Proceed");
            using var secure=new SslStream(tcp,true);
            var options=new SslServerAuthenticationOptions{AllowTlsResume=false,ServerCertificate=certificate,EnabledSslProtocols=protocol};
            await secure.AuthenticateAsServerAsync(options,token);
            Secured=secure.IsEncrypted&&secure.IsAuthenticated;Actual=secure.SslProtocol;
            using var reader=new StreamReader(secure,encoding,false,1024,true);
            using var passive=new TcpListener(IPAddress.Loopback,0);
            bool protect=false;
            while(await reader.ReadLineAsync(token) is {} command){
                switch(command.Split(' ')[0]){
                    case "USER": Login=true;await Reply(secure,"331 Continue");break;
                    case "PASS": await Reply(secure,"230 OK");break;
                    case "PROT": protect=command=="PROT P";await Reply(secure,protect?"200 Private":"534 Private required");break;
                    case "PWD": await Reply(secure,"257 \"/\"");break;
                    case "PASV":case "EPSV":
                        passive.Start();
                        var p=((IPEndPoint)passive.LocalEndpoint).Port;
                        await Reply(secure,command[0]=='E'?$"229 (|||{p}|)":$"227 Entering Passive Mode (127,0,0,1,{p/256},{p%256})");break;
                    case "STOR":case "NLST":case "LIST":
                        if(!protect){await Reply(secure,"534 Private required");break;}
                        await Reply(secure,"150 Opening data");
                        using(var client=await passive.AcceptTcpClientAsync(token))
                        using(var data=new SslStream(client.GetStream())){
                            await data.AuthenticateAsServerAsync(options,token);
                            Private=data.IsEncrypted&&data.IsAuthenticated&&data.SslProtocol==Actual;
                            if(command.StartsWith("STOR ")){
                                var buffer=new byte[4096];
                                using var stream=new MemoryStream();
                                while(true){
                                    int length;
                                    try{length=await data.ReadAsync(buffer,token);}
                                    catch(IOException){Console.WriteLine("Read before disconnect "+stream.Length+" "+data.SslProtocol);throw;}
                                    if(length==0)break;
                                    if(stream.Length+length>500000)throw new InvalidDataException("fixture capacity");
                                    stream.Write(buffer,0,length);
                                }
                                Bytes=stream.ToArray();
                            }else await Reply(data,"sample.png");
                        }
                        await Reply(secure,"226 Completed");break;
                    case "QUIT":await Reply(secure,"221 Done");return;
                    default:await Reply(secure,"200 OK");break;
                }
            }
        }
        public void Dispose()=>server.Stop();
    }
    static async Task Main()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var token=timeout.Token;
        using var rootKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var rootReq=new CertificateRequest("CN=PrismSnap isolated test root",rootKey,HashAlgorithmName.SHA256);
        rootReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true,false,0,true));
        rootReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign|X509KeyUsageFlags.CrlSign,true));
        var now=DateTimeOffset.UtcNow;
        using var root=rootReq.CreateSelfSigned(now.AddHours(-1),now.AddHours(1));
        using var serverKey=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req=new CertificateRequest("CN=127.0.0.1",serverKey,HashAlgorithmName.SHA256);
        var san=new SubjectAlternativeNameBuilder();san.AddIpAddress(IPAddress.Loopback);san.AddDnsName("localhost");req.CertificateExtensions.Add(san.Build());
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false,false,0,true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection{new Oid("1.3.6.1.5.5.7.3.1")},true));
        using var publicCert=req.Create(root,now.AddMinutes(-5),now.AddMinutes(20),RandomNumberGenerator.GetBytes(16));
        using var ephemeral=publicCert.CopyWithPrivateKey(serverKey);
        // Let Schannel use a temporary key container. No certificate is installed.
        var pfx=ephemeral.Export(X509ContentType.Pfx);
        using var certificate=X509CertificateLoader.LoadPkcs12(pfx,null,X509KeyStorageFlags.DefaultKeySet);
        CryptographicOperations.ZeroMemory(pfx);
        var user=new NetworkCredential("anonymous","fixture");
        var data=RandomNumberGenerator.GetBytes(131149);
        using(var untrusted=new Listener(SslProtocols.Tls12)){
            var job=untrusted.Handle(certificate,token);
            bool rejected=false;
            try{await FtpTransfer.Run(new("127.0.0.1",untrusted.Port),user,null,null,token);}
            catch(Exception e)when(e is WebException or AuthenticationException or IOException){Console.WriteLine("Unknown issuer: "+e.GetBaseException().Message);rejected=e.GetBaseException() is AuthenticationException;}
            try{await job;}catch(Exception e)when(e is AuthenticationException or IOException){Console.WriteLine("Peer: "+e.GetBaseException().Message);}
            Assert(rejected&&untrusted.Upgraded&&!untrusted.Login,"reject","默认策略拒绝未受信任的回环服务，未发送登录信息");
        }
        FtpTransfer.Issuer=root;
        var offers=OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)?
            new[]{SslProtocols.Tls13,SslProtocols.None,SslProtocols.Tls12,SslProtocols.Tls13}:
            new[]{SslProtocols.None,SslProtocols.Tls12};
        int session=0;
        foreach(var protocol in offers){
            string id="s"+(++session);
            string mode=protocol==SslProtocols.None?"系统协商":protocol==SslProtocols.Tls13?"限定 TLS 1.3":"限定 TLS 1.2";
            foreach(bool upload in new[]{false,true}){
                using var local=new Listener(protocol);var job=local.Handle(certificate,token);
                var profile=new ServerProfile("127.0.0.1",local.Port,Tls:true,Passive:true);
                try{await FtpTransfer.Run(profile,user,upload?data:null,upload?"fixture.dat":null,token);}
                catch{if(job.IsFaulted)Console.WriteLine(job.Exception);throw;}
                await job;
                Assert(local.Upgraded&&local.Secured&&local.Login&&local.Private&&(protocol==SslProtocols.None||local.Actual==protocol),id+(upload?".upload":".list"),
                    mode+"，实测 "+(local.Actual==SslProtocols.Tls13?"TLS 1.3":"TLS 1.2")+" "+(upload?"上传":"列目录")+"的控制和数据通道均已使用 TLS");
                if(upload)Assert(local.Bytes!=null&&data.SequenceEqual(local.Bytes),id+".payload","对照上传前后全部 131149 字节");
            }
        }
    }
}
namespace PrismSnap
{
    internal static partial class FtpTransfer
    {
        // This file is excluded from the application. Trust only the local, ephemeral issuer in this console.
        internal static X509Certificate2? Issuer;
        static partial void ConfigureFixture(SslClientAuthenticationOptions options)
        {
            if(Issuer==null)return;
            if(options.TargetHost!="127.0.0.1")throw new InvalidOperationException("loopback only");
            var policy=new X509ChainPolicy{
                TrustMode=X509ChainTrustMode.CustomRootTrust,DisableCertificateDownloads=true,RevocationMode=X509RevocationMode.NoCheck
            };
            policy.CustomTrustStore.Add(Issuer);
            policy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
            options.CertificateChainPolicy=policy;
        }
    }
}

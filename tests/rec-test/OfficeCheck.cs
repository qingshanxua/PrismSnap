using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows.Media.Imaging;
using PrismSnap;

internal static class OfficeCheck
{
    internal static void Run()
    {
        string path=Path.GetFullPath("cover.png");
        bool failed=false;
        foreach(var (kind,extension,inner) in new[]{("word","docx","word/"),("excel","xlsx","xl/"),("powerpoint","pptx","ppt/")})
        {
            try{
                string file=Path.GetFullPath("office."+extension);
                if(File.Exists(file))throw new IOException("Output already exists.");
                Send.Office(kind,path,file);
                using var package=ZipFile.OpenRead(file);
                var images=package.Entries.Where(e=>e.FullName.StartsWith(inner+"media/image")).ToArray();
                if(images.Length!=1)throw new Exception("Wrong number of embedded images.");
                using var zip=images[0].Open();
                using var stream=new MemoryStream();zip.CopyTo(stream);stream.Position=0;
                var real=BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                if(real.PixelWidth!=384||real.PixelHeight!=216)throw new IOException("Unexpected dimensions");
                var output=$"office.{kind}\tPASS\t{images[0].FullName}，384 × 216，{images[0].Length} 字节";
                File.AppendAllText("office.tsv",output+"\n");Console.WriteLine(output);
            }catch(Exception ex){
                string status=ex.Message.Contains("活动的 Office")||ex.Message.Contains("桌面组件")?"SKIP":"FAIL";
                if(status=="FAIL")failed=true;
                File.AppendAllText("office.tsv",$"office.{kind}\t{status}\t{ex.GetBaseException().Message.Replace('\n',' ')}\n");Console.WriteLine(ex);
            }finally{GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();GC.WaitForPendingFinalizers();}
        }
        Environment.ExitCode=failed?1:0;
    }
}

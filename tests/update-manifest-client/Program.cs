using System;
using System.Security.Cryptography;
using System.Text;
using MasanUpdater;
using MASAN_SERIALIZATION.Infrastructure;
class Program {
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
 static int Main(){try{
  using(var rsa=RSA.Create(3072)){
   var client=new UpdateManifestClient();
   foreach(var url in new[]{"http://localhost/manifest","file:///C:/manifest","ftp://localhost/manifest"})
    Check(client.FetchAsync(new Uri(url),rsa,"2.0.0","1.0.0",p=>p=="MASAN-SERIALIZATION.exe").GetAwaiter().GetResult().Error==ManifestClientError.InvalidRequest,"reject "+url);
   var m=new UpdateManifest{SchemaVersion=1,ProductId="MASAN-SERIALIZATION",Rid="win-x64",Version="2.0.1",MinLauncherVersion="1.0.0",Channel="pilot",PackageUrl="https://example.invalid/app.zip",PackageSize=1,PackageSha256=new string('a',64)};
   m.Files.Add(new UpdateFile{Path="MASAN-SERIALIZATION.exe",Size=1,Sha256=new string('b',64)});
   Func<ManifestClientResult> verify=()=>{
    m.Signature=Convert.ToBase64String(rsa.SignData(ManifestCanonicalizer.GetBytes(m),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
    string payload=ManifestCanonicalizer.Build(m);string json=payload.Substring(0,payload.Length-1)+",\"signature\":\""+m.Signature+"\"}";
    return UpdateManifestClient.Verify(Encoding.UTF8.GetBytes(json),rsa,"2.0.0","1.0.0",p=>p=="MASAN-SERIALIZATION.exe");};
   Check(verify().Success,"signed JSON accepted");
   m.ProductId="OTHER";Check(verify().Error==ManifestClientError.VerificationFailed,"wrong product");m.ProductId="MASAN-SERIALIZATION";
   m.Rid="win-x86";Check(verify().Error==ManifestClientError.VerificationFailed,"wrong RID");m.Rid="win-x64";
   m.Version="1.0.0";Check(verify().Error==ManifestClientError.VerificationFailed,"downgrade");m.Version="2.0.1";
   m.MinLauncherVersion="9.0.0";Check(verify().Error==ManifestClientError.VerificationFailed,"launcher too old");
   Check(UpdateManifestClient.Verify(Encoding.UTF8.GetBytes("{"),rsa,"2.0.0","1.0.0",p=>true).Error==ManifestClientError.InvalidJson,"invalid JSON");
  }return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}

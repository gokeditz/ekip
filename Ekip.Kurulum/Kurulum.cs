using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using Microsoft.Win32;

namespace Ekip.Kurulum;

// Kurma ve kaldırma işleri. Her şey kullanıcının kendi klasörüne ve kendi kayıt defteri dalına (HKCU) yazılır:
// yönetici izni gerekmez, uygulama kendini güncelleyebilir (klasör yazılabilir).
public static class Kurulum
{
    public const string Ad = "Uygulama";
    public const string ExeAdi = "Uygulama.exe";
    public const string IndirmeAdresi = "https://github.com/gokeditz/ekip/releases/latest/download/Uygulama-Windows.zip";

    public static string Klasor => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Ad);
    public static string Exe => Path.Combine(Klasor, ExeAdi);
    private static string KaldiriciYolu => Path.Combine(Klasor, "Uygulama-Kurulum.exe");
    private static string BaslatKisayolu => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Ad + ".lnk");
    private static string MasaustuKisayolu => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Ad + ".lnk");
    private const string KaldirmaAnahtari = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Uygulama";
    // Uygulamanın eski adlarıyla da çalışıyor olabilir (Ekip.Uygulama.exe, 31Hane.exe).
    private static readonly string[] SurecAdlari = ["Uygulama", "Ekip.Uygulama", "31Hane"];

    public static bool KuruluMu => File.Exists(Exe);

    // ---- Kurma ----

    public static async Task Kur(bool masaustu, IProgress<(int yuzde, string yazi)> ilerleme)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | SecurityProtocolType.Tls13;
        var gecici = Path.Combine(Path.GetTempPath(), "uygulama-kurulum-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(gecici);
        try
        {
            // 1) İndir
            var zip = Path.Combine(gecici, "uygulama.zip");
            ilerleme.Report((0, "İndiriliyor…"));
            using (var wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "Uygulama-Kurulum");
                wc.DownloadProgressChanged += (_, e) =>
                {
                    var mb = e.BytesReceived / 1024.0 / 1024.0;
                    var toplam = e.TotalBytesToReceive > 0 ? $" / {e.TotalBytesToReceive / 1024.0 / 1024.0:0} MB" : " MB";
                    ilerleme.Report(((int)(e.ProgressPercentage * 0.85), $"İndiriliyor… {mb:0.0}{toplam}"));
                };
                await wc.DownloadFileTaskAsync(new Uri(IndirmeAdresi), zip);
            }

            // 2) Aç
            ilerleme.Report((86, "Dosyalar açılıyor…"));
            var acilan = Path.Combine(gecici, "dosyalar");
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, acilan));
            var kaynakExe = new[] { "Uygulama.exe", "31Hane.exe", "Ekip.Uygulama.exe" }.Select(a => Path.Combine(acilan, a)).FirstOrDefault(File.Exists)
                ?? throw new InvalidOperationException("İndirilen pakette uygulama bulunamadı.");

            // 3) Yerleştir (eski adlı exe'ler temizlenir)
            ilerleme.Report((92, "Kuruluyor…"));
            Directory.CreateDirectory(Klasor);
            foreach (var eski in new[] { "31Hane.exe", "Ekip.Uygulama.exe" }) Sil(Path.Combine(Klasor, eski));
            await Task.Run(() =>
            {
                foreach (var dosya in Directory.GetFiles(acilan))
                {
                    var hedef = dosya == kaynakExe ? Exe : Path.Combine(Klasor, Path.GetFileName(dosya));
                    File.Copy(dosya, hedef, overwrite: true);
                }
                // Kaldırma için kurulum dosyasının kendisi de klasöre konur.
                var ben = Process.GetCurrentProcess().MainModule!.FileName;
                if (!ben.Equals(KaldiriciYolu, StringComparison.OrdinalIgnoreCase)) File.Copy(ben, KaldiriciYolu, overwrite: true);
            });

            // 4) Kısayollar ve "Programlar ve Özellikler" kaydı
            ilerleme.Report((97, "Kısayollar oluşturuluyor…"));
            Kisayol(BaslatKisayolu);
            if (masaustu) Kisayol(MasaustuKisayolu); else Sil(MasaustuKisayolu);
            KayitYaz();
            ilerleme.Report((100, "Kurulum tamamlandı."));
        }
        finally
        {
            try { Directory.Delete(gecici, true); } catch { }
        }
    }

    public static void Baslat()
    {
        try { Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true, WorkingDirectory = Klasor }); } catch { }
    }

    // Kurulum klasöründen çalışan uygulama kopyaları (güncellerken/kaldırırken kapatılmalı).
    public static List<Process> AcikKopyalar()
    {
        var liste = new List<Process>();
        foreach (var ad in SurecAdlari)
            foreach (var p in Process.GetProcessesByName(ad))
            {
                try
                {
                    var yol = p.MainModule?.FileName ?? "";
                    if (yol.StartsWith(Klasor, StringComparison.OrdinalIgnoreCase)) liste.Add(p); else p.Dispose();
                }
                catch { p.Dispose(); }
            }
        return liste;
    }

    public static void KopyalariKapat()
    {
        foreach (var p in AcikKopyalar())
        {
            try { p.Kill(); p.WaitForExit(5000); } catch { }
            p.Dispose();
        }
    }

    // ---- Kaldırma ----

    // Klasörün içinden çalışan exe kendini silemez: önce geçici klasöre kopyalanıp oradan kaldırma yapılır.
    public static bool KaldirmayiGeciciyeTasi(string[] args)
    {
        var ben = Process.GetCurrentProcess().MainModule!.FileName;
        if (!ben.StartsWith(Klasor, StringComparison.OrdinalIgnoreCase)) return false;
        var kopya = Path.Combine(Path.GetTempPath(), "Uygulama-Kaldir.exe");
        File.Copy(ben, kopya, overwrite: true);
        Process.Start(new ProcessStartInfo(kopya, string.Join(" ", args)) { UseShellExecute = false });
        return true;
    }

    public static void Kaldir(bool ayarlariSil)
    {
        KopyalariKapat();
        Sil(BaslatKisayolu);
        Sil(MasaustuKisayolu);
        try { Registry.CurrentUser.DeleteSubKeyTree(KaldirmaAnahtari, throwOnMissingSubKey: false); } catch { }
        for (int i = 0; i < 5 && Directory.Exists(Klasor); i++)
        {
            try { Directory.Delete(Klasor, true); } catch { Thread.Sleep(600); }
        }
        if (ayarlariSil)
        {
            // Ayarlar, oturum ve önbellek (uygulama içi adı eski: "Ekip").
            foreach (var kok in new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData })
            {
                var d = Path.Combine(Environment.GetFolderPath(kok), "Ekip");
                try { if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
            }
        }
    }

    // ---- Yardımcılar ----

    private static void Kisayol(string yol)
    {
        // Windows'un kendi kısayol nesnesi (WScript.Shell); ek kütüphane gerekmez.
        var tur = Type.GetTypeFromProgID("WScript.Shell")!;
        dynamic kabuk = Activator.CreateInstance(tur)!;
        try
        {
            dynamic k = kabuk.CreateShortcut(yol);
            k.TargetPath = Exe;
            k.WorkingDirectory = Klasor;
            k.IconLocation = Exe + ",0";
            k.Description = "Arkadaşlarınla, oyunun tam içinde.";
            k.Save();
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(kabuk); }
    }

    private static void KayitYaz()
    {
        using var a = Registry.CurrentUser.CreateSubKey(KaldirmaAnahtari);
        a.SetValue("DisplayName", Ad);
        a.SetValue("DisplayIcon", Exe + ",0");
        a.SetValue("Publisher", Ad);
        a.SetValue("InstallLocation", Klasor);
        a.SetValue("UninstallString", $"\"{KaldiriciYolu}\" /kaldir");
        a.SetValue("NoModify", 1, RegistryValueKind.DWord);
        a.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        try
        {
            var surum = FileVersionInfo.GetVersionInfo(Exe).ProductVersion?.Split('+')[0];
            if (!string.IsNullOrEmpty(surum)) a.SetValue("DisplayVersion", surum);
            a.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024), RegistryValueKind.DWord);
        }
        catch { }
    }

    private static void Sil(string yol)
    {
        try { if (File.Exists(yol)) File.Delete(yol); } catch { }
    }
}

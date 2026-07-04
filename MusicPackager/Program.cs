using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Principal;

Console.OutputEncoding = System.Text.Encoding.UTF8;
Console.Title = "MusicShare Setup";

// ── Admin check ──────────────────────
if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
{
    Console.WriteLine("ERROR: Please right-click and Run as Administrator.");
    Console.WriteLine("       需要管理员权限来安装驱动程序。");
    Console.WriteLine("\nPress any key to exit...");
    Console.ReadKey();
    return 1;
}

Console.WriteLine("============================================");
Console.WriteLine("  MusicShare - One Click Installer");
Console.WriteLine("  Version 1.0");
Console.WriteLine("============================================");
Console.WriteLine();

// ── Extract bundle ───────────────────
string tempDir = Path.Combine(Path.GetTempPath(), "MusicShare_Setup_" + Guid.NewGuid().ToString("N")[..8]);
Console.WriteLine($"[*] Extracting files to: {tempDir}");
Directory.CreateDirectory(tempDir);

try
{
    using var stream = Assembly.GetExecutingAssembly()
        .GetManifestResourceStream("MusicPackager.bundle.zip");
    if (stream == null)
    {
        Console.WriteLine("ERROR: Bundle not found in executable.");
        Console.WriteLine("\nPress any key to exit...");
        Console.ReadKey();
        return 1;
    }

    using var archive = new ZipArchive(stream);
    archive.ExtractToDirectory(tempDir);
    Console.WriteLine("[OK] Files extracted successfully.");
}
catch (Exception ex)
{
    Console.WriteLine($"ERROR extracting bundle: {ex.Message}");
    Console.WriteLine("\nPress any key to exit...");
    Console.ReadKey();
    return 1;
}

// ── Check driver status ─────────────
bool cableInstalled = IsDriverInstalled("CABLE");
bool vaioInstalled = IsDriverInstalled("VoiceMeeter");

Console.WriteLine();
Console.WriteLine("Driver status:");
Console.WriteLine($"  VB-Cable:       {(cableInstalled ? "Already installed" : "Not installed")}");
Console.WriteLine($"  VoiceMeeter VAIO: {(vaioInstalled ? "Already installed" : "Not installed")}");
Console.WriteLine();

// ── Install VB-Cable ────────────────
if (!cableInstalled)
{
    Console.WriteLine("============================================");
    Console.WriteLine("  [1/2] Installing VB-Audio Virtual Cable");
    Console.WriteLine("============================================");
    InstallDriver("VB-Cable", tempDir, "VBCABLE", "VBCABLE_Setup_x64.exe", "VBCABLE_Setup.exe");
}
else
{
    Console.WriteLine("[SKIP] VB-Cable already installed.");
}

// ── Install VoiceMeeter VAIO ─────────
if (!vaioInstalled)
{
    Console.WriteLine();
    Console.WriteLine("============================================");
    Console.WriteLine("  [2/2] Installing VoiceMeeter VAIO");
    Console.WriteLine("============================================");
    InstallDriver("VoiceMeeter VAIO", tempDir, "VoiceMeeterVAIO", "02-VBVM_VAIO_x64.exe", "02-VBVM_VAIO.exe");
}
else
{
    Console.WriteLine("[SKIP] VoiceMeeter VAIO already installed.");
}

// ── Copy app files ──────────────────
Console.WriteLine();
Console.WriteLine("============================================");
Console.WriteLine("  Copying application files...");
Console.WriteLine("============================================");

string installDir = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
    "MusicShare");
Directory.CreateDirectory(installDir);

string appSource = Path.Combine(tempDir, "app");
try
{
    CopyDirectory(appSource, installDir);
    Console.WriteLine($"[OK] Application installed to: {installDir}");
}
catch (Exception ex)
{
    Console.WriteLine($"ERROR copying app: {ex.Message}");
}

// ── Create desktop shortcut ──────────
try
{
    string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    string shortcutPath = Path.Combine(desktop, "MusicShare.lnk");
    CreateShortcut(shortcutPath, Path.Combine(installDir, "MusicShare.UI.exe"));
    Console.WriteLine($"[OK] Desktop shortcut created: MusicShare");
}
catch (Exception ex)
{
    Console.WriteLine($"WARN: Could not create shortcut: {ex.Message}");
}

// ── Cleanup ──────────────────────────
try
{
    Directory.Delete(tempDir, true);
    Console.WriteLine("[OK] Temp files cleaned up.");
}
catch { /* ignore cleanup errors */ }

// ── Done ─────────────────────────────
Console.WriteLine();
Console.WriteLine("============================================");
Console.WriteLine("  Installation Complete!");
Console.WriteLine("============================================");
Console.WriteLine();
Console.WriteLine("  App location: " + installDir);
Console.WriteLine("  Shortcut:     Desktop -> MusicShare");
Console.WriteLine();
Console.WriteLine("  How to use:");
Console.WriteLine("    1. Double-click MusicShare on desktop");
Console.WriteLine("    2. In music app, set output to \"CABLE Input\"");
Console.WriteLine("    3. In voice chat, set mic to \"VoiceMeeter Output\"");
Console.WriteLine("    4. Click Start Sharing in MusicShare");
Console.WriteLine();
Console.WriteLine("  NOTE: If drivers don't appear, reboot your PC.");
Console.WriteLine();
Console.WriteLine("Press any key to exit...");
Console.ReadKey();
return 0;

// ── Helper Methods ───────────────────

static bool IsDriverInstalled(string keyword)
{
    try
    {
        var psi = new ProcessStartInfo
        {
            FileName = "pnputil",
            Arguments = "/enum-devices /class AudioEndpoint",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi);
        if (proc == null) return false;
        string output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        return output.Contains(keyword, StringComparison.OrdinalIgnoreCase);
    }
    catch
    {
        return false;
    }
}

static void InstallDriver(string name, string tempDir, string driverDir,
    string x64Exe, string x86Exe)
{
    string dir = Path.Combine(tempDir, "drivers", driverDir);

    if (!Directory.Exists(dir))
    {
        Console.WriteLine($"[ERROR] Driver directory not found: {dir}");
        return;
    }

    string? exe = null;
    if (File.Exists(Path.Combine(dir, x64Exe)))
        exe = x64Exe;
    else if (File.Exists(Path.Combine(dir, x86Exe)))
        exe = x86Exe;

    if (exe == null)
    {
        Console.WriteLine($"[ERROR] Driver installer not found in: {dir}");
        Console.WriteLine($"        Looking for: {x64Exe} or {x86Exe}");
        return;
    }

    Console.WriteLine($"[*] Installing {name} (silent)...");
    Console.WriteLine($"    Running: {exe}");

    // Write a BAT helper that cd's to the driver dir, then runs the installer.
    // This is needed because Windows "runas" ignores WorkingDirectory.
    string batPath = Path.Combine(dir, "_install_" + driverDir + ".bat");
    File.WriteAllText(batPath,
        $"@echo off\r\n" +
        $"cd /d \"{dir}\"\r\n" +
        $"\"{Path.Combine(dir, exe)}\" /S\r\n" +
        $"del \"%~f0\"\r\n");

    try
    {
        var psi = new ProcessStartInfo
        {
            FileName = batPath,
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi);
        if (proc == null)
        {
            Console.WriteLine($"[WARN] Could not start installer for {name}.");
            Console.WriteLine($"       Please run manually: {Path.Combine(dir, exe)}");
            return;
        }

        Console.Write($"    Waiting for {name} install to complete");
        bool exited = proc.WaitForExit(120000);
        if (exited)
        {
            Console.WriteLine();
            Console.WriteLine($"[OK] {name} installation completed (exit code: {proc.ExitCode})");
        }
        else
        {
            Console.WriteLine();
            Console.WriteLine($"[WARN] {name} install timed out (2 minutes) - continuing anyway.");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[ERROR] {name} install failed: {ex.Message}");
        Console.WriteLine($"       Please run manually: {Path.Combine(dir, exe)}");
    }
}

static void CopyDirectory(string source, string target)
{
    var sourceDir = new DirectoryInfo(source);
    var targetDir = new DirectoryInfo(target);
    if (!targetDir.Exists) targetDir.Create();

    foreach (var file in sourceDir.GetFiles())
    {
        file.CopyTo(Path.Combine(targetDir.FullName, file.Name), true);
    }
    foreach (var subDir in sourceDir.GetDirectories())
    {
        CopyDirectory(subDir.FullName, Path.Combine(targetDir.FullName, subDir.Name));
    }
}

static void CreateShortcut(string shortcutPath, string targetPath)
{
    if (File.Exists(shortcutPath))
        File.Delete(shortcutPath);

    try
    {
        // Using WScript.Shell COM object
        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null)
        {
            Console.WriteLine("[WARN] Cannot create shortcut: WScript.Shell not available.");
            return;
        }
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        shortcut.TargetPath = targetPath;
        shortcut.WorkingDirectory = Path.GetDirectoryName(targetPath);
        shortcut.Description = "MusicShare - Share music with friends";
        shortcut.IconLocation = targetPath + ",0";
        shortcut.Save();
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[WARN] Shortcut creation failed: {ex.Message}");
        // Fallback: simple .url file
        try
        {
            string urlPath = Path.ChangeExtension(shortcutPath, ".url");
            File.WriteAllText(urlPath,
                "[InternetShortcut]\r\n" +
                $"URL=file:///{targetPath.Replace('\\', '/')}\r\n" +
                $"WorkingDirectory={Path.GetDirectoryName(targetPath)!.Replace('\\', '/')}\r\n");
            Console.WriteLine($"[OK] Created .url shortcut instead: {urlPath}");
        }
        catch { /* give up */ }
    }
}

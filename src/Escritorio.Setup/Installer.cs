using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace Escritorio.Setup
{
    /// <summary>Copia os arquivos e registra o app no Windows.</summary>
    /// <param name="stopApp">Fecha o escritório, que mantém os arquivos em uso.</param>
    internal sealed class Installer(InstallTarget target, Action stopApp)
    {
        private const string ValueName = "Escritorio";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Escritorio";

        public bool IsInstalled => File.Exists(target.AppProgram);

        public bool HasDesktopShortcut => File.Exists(target.DesktopShortcut);

        public bool StartsWithWindows
        {
            get
            {
                using var run = target.Registry.OpenSubKey(RunKey);
                using var approved = target.Registry.OpenSubKey(ApprovedKey);

                // O Gerenciador de Tarefas desativa sem apagar o registro: marca o primeiro byte como ímpar.
                var isBlocked = approved?.GetValue(ValueName) is byte[] { Length: > 0 } state && (state[0] & 1) == 1;
                return run?.GetValue(ValueName) != null && !isBlocked;
            }
        }

        public void Install(Stream payload, bool desktopShortcut, bool startWithWindows)
        {
            // Extrai à parte: se faltar espaço, a versão instalada continua inteira.
            var staging = target.ProgramFolder + ".new";
            DeleteFolder(staging);
            using (var archive = new ZipArchive(payload, ZipArchiveMode.Read))
            {
                archive.ExtractToDirectory(staging);
            }

            ReplaceProgram(staging);
            SetStartWithWindows(startWithWindows);
            RegisterUninstaller();
            CreateShortcut(target.StartMenuShortcut);
            if (desktopShortcut)
            {
                CreateShortcut(target.DesktopShortcut);
            }
            else
            {
                DeleteOwnShortcut(target.DesktopShortcut);
            }
        }

        /// <summary>Desfaz a instalação, menos a pasta do programa, que contém o próprio desinstalador.</summary>
        public void Unregister()
        {
            stopApp();
            SetStartWithWindows(false);
            DeleteOwnShortcut(target.StartMenuShortcut);
            DeleteOwnShortcut(target.DesktopShortcut);
            target.Registry.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        }

        /// <summary>Só um escritório roda por vez, então qualquer um aberto impediria o novo de abrir.</summary>
        public static void StopApp()
        {
            var asked = EventWaitHandle.TryOpenExisting(@"Local\Escritorio.Exit", out var exit);
            if (asked)
            {
                using (exit)
                {
                    exit.Set();
                }
            }

            foreach (var process in Process.GetProcessesByName("Escritorio"))
            {
                try
                {
                    if (!process.WaitForExit(asked ? 5000 : 0))
                    {
                        process.Kill();
                        process.WaitForExit();
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
                {
                    // Já fechou sozinho, ou é de outro usuário do Windows.
                }
            }
        }

        private void ReplaceProgram(string staging)
        {
            var previous = target.ProgramFolder + ".old";
            DeleteFolder(previous);
            stopApp();
            if (Directory.Exists(target.ProgramFolder))
            {
                Directory.Move(target.ProgramFolder, previous);
            }

            try
            {
                Directory.Move(staging, target.ProgramFolder);
            }
            catch when (Directory.Exists(previous))
            {
                Directory.Move(previous, target.ProgramFolder);
                throw;
            }

            try
            {
                DeleteFolder(previous);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Uma sobra em uso não é motivo para a instalação falhar.
            }
        }

        private void SetStartWithWindows(bool isEnabled)
        {
            using var run = target.Registry.CreateSubKey(RunKey);
            using var approved = target.Registry.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(ValueName, throwOnMissingValue: false);
            if (isEnabled)
            {
                run.SetValue(ValueName, $"\"{target.AppProgram}\"");
            }
            else
            {
                run.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }

        private void RegisterUninstaller()
        {
            var size = new DirectoryInfo(target.ProgramFolder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(file => file.Length);
            using var key = target.Registry.CreateSubKey(UninstallKey);
            key.SetValue("DisplayName", InstallTarget.AppName);
            key.SetValue("DisplayIcon", target.AppProgram);
            key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            key.SetValue("Publisher", InstallTarget.AppName);
            key.SetValue("InstallLocation", target.ProgramFolder);
            key.SetValue("UninstallString", $"\"{target.Uninstaller}\"");
            key.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        private void CreateShortcut(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var shortcut = OpenShortcut(path);
            shortcut.TargetPath = target.AppProgram;
            shortcut.WorkingDirectory = target.ProgramFolder;
            shortcut.IconLocation = target.AppProgram + ",0";
            shortcut.Description = "Mostra seus agentes de IA trabalhando";
            shortcut.Save();
        }

        // Um atalho com o mesmo nome pode ser da pessoa e apontar para outro lugar.
        private void DeleteOwnShortcut(string path)
        {
            if (File.Exists(path)
                && string.Equals((string)OpenShortcut(path).TargetPath, target.AppProgram, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
            }
        }

        private static dynamic OpenShortcut(string path)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true));
            return shell.CreateShortcut(path);
        }

        private static void DeleteFolder(string folder)
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}

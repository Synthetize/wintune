using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.Win32;

namespace WinTune.Core;

/// <summary>How a program starts with Windows.</summary>
public enum StartupKind
{
    /// <summary>A value in a "Run" key of the registry.</summary>
    Registry,

    /// <summary>A file in a Startup folder.</summary>
    Folder,

    /// <summary>A Store / MSIX app that declares a startup task in its package (e.g. Xbox).</summary>
    Package,

    /// <summary>A scheduled task that runs at sign-in or at boot (not shown by Task Manager).</summary>
    ScheduledTask,
}

/// <summary>A program that starts with Windows.</summary>
public sealed class StartupEntry
{
    public required string Name { get; init; }

    public required string Command { get; init; }

    /// <summary>Where it starts from, shown next to the name.</summary>
    public required string Source { get; init; }

    public required StartupKind Kind { get; init; }

    /// <summary>Registry and Folder: where Windows remembers whether the entry is enabled (the same place Task Manager uses).</summary>
    public RegistryHive ApprovedHive { get; init; } = RegistryHive.CurrentUser;

    public string ApprovedPath { get; init; } = "";

    public string ValueName { get; init; } = "";

    /// <summary>Package: family name (e.g. Microsoft.GamingApp_8wekyb3d8bbwe) and id of the startup task.</summary>
    public string PackageFamilyName { get; init; } = "";

    public string TaskId { get; init; } = "";

    /// <summary>Package: state declared by the app, used until the user changes it.</summary>
    public bool DefaultEnabled { get; init; }

    /// <summary>ScheduledTask: full path of the task (e.g. \WinTune\Start WinTune).</summary>
    public string TaskPath { get; init; } = "";
}

/// <summary>
/// Lists the programs that start automatically and turns them on or off.
/// Run keys and Startup folders: as Task Manager does, the entry stays in place and only the state in "StartupApproved" changes.
/// Store apps: the state of the startup task, stored where Task Manager and Settings store it.
/// Scheduled tasks at sign-in or boot (outside the \Microsoft folder): the task is enabled or disabled.
/// </summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunKey32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedBase = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    private const string AppModelBase = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\";
    private const string PackageRepository = AppModelBase + @"Repository\Packages";
    private const string PackageStateBase = AppModelBase + @"SystemAppData\";

    // Values of "State" for the startup task of a package (enum StartupTaskState).
    private const int PackageDisabled = 0;
    private const int PackageDisabledByUser = 1;
    private const int PackageEnabled = 2;
    private const int PackageDisabledByPolicy = 3;
    private const int PackageEnabledByPolicy = 4;

    private const int TriggerBoot = 8;
    private const int TriggerLogon = 9;

    public static List<StartupEntry> List()
    {
        var entries = new List<StartupEntry>();

        AddRegistryEntries(entries, RegistryHive.CurrentUser, RunKey, "User", "Run");
        AddRegistryEntries(entries, RegistryHive.LocalMachine, RunKey, "All users", "Run");
        AddRegistryEntries(entries, RegistryHive.LocalMachine, RunKey32, "All users (32-bit)", "Run32");

        AddFolderEntries(
            entries,
            Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            RegistryHive.CurrentUser,
            "Startup folder (user)");

        AddFolderEntries(
            entries,
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
            RegistryHive.LocalMachine,
            "Startup folder (all users)");

        AddPackageEntries(entries);
        AddScheduledTaskEntries(entries);

        return entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static bool IsEnabled(StartupEntry entry)
    {
        switch (entry.Kind)
        {
            case StartupKind.Package:
                int? state = ReadPackageState(entry);
                return state is null ? entry.DefaultEnabled : state is PackageEnabled or PackageEnabledByPolicy;

            case StartupKind.ScheduledTask:
                dynamic? task = GetTask(entry.TaskPath);
                return task is not null && (bool)task.Enabled;

            default:
                byte[]? approved = RegistryUtil.GetBinary(entry.ApprovedHive, entry.ApprovedPath, entry.ValueName);

                // No value means enabled. First byte even (02, 06) = enabled, odd (03, 07) = disabled.
                return approved is null || approved.Length == 0 || (approved[0] & 1) == 0;
        }
    }

    /// <summary>False when the state is imposed by a group policy and cannot be changed here.</summary>
    public static bool CanChange(StartupEntry entry)
    {
        if (entry.Kind != StartupKind.Package)
        {
            return true;
        }

        int? state = ReadPackageState(entry);
        return state is not (PackageDisabledByPolicy or PackageEnabledByPolicy);
    }

    public static void SetEnabled(StartupEntry entry, bool enabled)
    {
        switch (entry.Kind)
        {
            case StartupKind.Package:
                if (!CanChange(entry))
                {
                    throw new InvalidOperationException("The state is set by a group policy.");
                }

                RegistryUtil.SetDword(
                    RegistryHive.CurrentUser,
                    PackageStateBase + entry.PackageFamilyName + "\\" + entry.TaskId,
                    "State",
                    enabled ? PackageEnabled : PackageDisabledByUser);
                return;

            case StartupKind.ScheduledTask:
                dynamic task = GetTask(entry.TaskPath) ?? throw new InvalidOperationException("The scheduled task no longer exists.");
                task.Enabled = enabled;
                return;

            default:
                var state = new byte[12];

                if (enabled)
                {
                    state[0] = 0x02;
                }
                else
                {
                    state[0] = 0x03;
                    BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(state, 4);
                }

                RegistryUtil.SetBinary(entry.ApprovedHive, entry.ApprovedPath, entry.ValueName, state);
                return;
        }
    }

    private static void AddRegistryEntries(List<StartupEntry> entries, RegistryHive hive, string runKey, string source, string approvedName)
    {
        Dictionary<string, string> values;
        try
        {
            values = RegistryUtil.GetStringValues(hive, runKey);
        }
        catch
        {
            return;
        }

        foreach (KeyValuePair<string, string> value in values)
        {
            entries.Add(new StartupEntry
            {
                Name = value.Key,
                Command = value.Value,
                Source = source,
                Kind = StartupKind.Registry,
                ApprovedHive = hive,
                ApprovedPath = ApprovedBase + approvedName,
                ValueName = value.Key,
            });
        }
    }

    private static void AddFolderEntries(List<StartupEntry> entries, string folder, RegistryHive hive, string source)
    {
        try
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                return;
            }

            foreach (string file in Directory.GetFiles(folder))
            {
                string fileName = Path.GetFileName(file);
                if (string.Equals(fileName, "desktop.ini", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                entries.Add(new StartupEntry
                {
                    Name = Path.GetFileNameWithoutExtension(file),
                    Command = file,
                    Source = source,
                    Kind = StartupKind.Folder,
                    ApprovedHive = hive,
                    ApprovedPath = ApprovedBase + "StartupFolder",
                    ValueName = fileName,
                });
            }
        }
        catch
        {
            // An unreadable folder is skipped.
        }
    }

    // ---------- Store / MSIX apps ----------

    /// <summary>
    /// The packages installed for the user are listed in the AppModel repository of the registry,
    /// with their folder. Each manifest is read to find the startup tasks ("windows.startupTask").
    /// </summary>
    private static void AddPackageEntries(List<StartupEntry> entries)
    {
        List<string> fullNames;
        try
        {
            fullNames = RegistryUtil.GetSubKeyNames(RegistryHive.CurrentUser, PackageRepository);
        }
        catch
        {
            return;
        }

        // The same app can appear with more versions (e.g. an update not yet cleaned up): one per family.
        var seenFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string fullName in fullNames.OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                string? family = FamilyName(fullName);
                if (family is null || seenFamilies.Contains(family))
                {
                    continue;
                }

                string key = PackageRepository + "\\" + fullName;
                string? root = RegistryUtil.GetString(RegistryHive.CurrentUser, key, "PackageRootFolder");
                if (string.IsNullOrEmpty(root))
                {
                    root = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                        "WindowsApps",
                        fullName);
                }

                string manifest = Path.Combine(root, "AppxManifest.xml");
                if (!File.Exists(manifest))
                {
                    continue;
                }

                // Frameworks and resource packages have no startup tasks: a quick text check avoids parsing them.
                string xml = File.ReadAllText(manifest);
                if (xml.IndexOf("windows.startupTask", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    seenFamilies.Add(family);
                    continue;
                }

                seenFamilies.Add(family);

                string packageName = fullName.Split('_')[0];
                string? appName = ResolveIndirect(RegistryUtil.GetString(RegistryHive.CurrentUser, key, "DisplayName"));

                foreach (XElement extension in XDocument.Parse(xml).Descendants()
                    .Where(e => e.Name.LocalName == "Extension"
                        && string.Equals((string?)e.Attribute("Category"), "windows.startupTask", StringComparison.OrdinalIgnoreCase)))
                {
                    XElement? task = extension.Elements().FirstOrDefault(e => e.Name.LocalName == "StartupTask");
                    string? taskId = (string?)task?.Attribute("TaskId");
                    if (task is null || string.IsNullOrEmpty(taskId))
                    {
                        continue;
                    }

                    string? taskName = ResolveResource(fullName, packageName, (string?)task.Attribute("DisplayName"));

                    string? executable = (string?)extension.Attribute("Executable")
                        ?? (string?)extension.Ancestors().FirstOrDefault(a => a.Name.LocalName == "Application")?.Attribute("Executable");

                    entries.Add(new StartupEntry
                    {
                        Name = !string.IsNullOrWhiteSpace(taskName) ? taskName : !string.IsNullOrWhiteSpace(appName) ? appName : packageName,
                        Command = string.IsNullOrEmpty(executable) ? root : Path.Combine(root, executable),
                        Source = "Store app",
                        Kind = StartupKind.Package,
                        PackageFamilyName = family,
                        TaskId = taskId,
                        DefaultEnabled = string.Equals((string?)task.Attribute("Enabled"), "true", StringComparison.OrdinalIgnoreCase),
                    });
                }
            }
            catch
            {
                // An unreadable package is skipped.
            }
        }
    }

    private static int? ReadPackageState(StartupEntry entry) =>
        RegistryUtil.GetDword(RegistryHive.CurrentUser, PackageStateBase + entry.PackageFamilyName + "\\" + entry.TaskId, "State");

    /// <summary>Name_Version_Architecture_ResourceId_PublisherId → Name_PublisherId.</summary>
    private static string? FamilyName(string fullName)
    {
        string[] parts = fullName.Split('_');
        return parts.Length == 5 ? parts[0] + "_" + parts[4] : null;
    }

    /// <summary>Text of the manifest: as it is, or looked up in the package resources if it is "ms-resource:...".</summary>
    private static string? ResolveResource(string fullName, string packageName, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (!value.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        string rest = value.Substring("ms-resource:".Length);
        string uri = rest.StartsWith("//") ? value
            : rest.StartsWith('/') ? "ms-resource://" + packageName + rest
            : "ms-resource://" + packageName + "/Resources/" + rest;

        return ResolveIndirect("@{" + fullName + "?" + uri + "}");
    }

    private static string? ResolveIndirect(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        if (!source.StartsWith('@'))
        {
            return source;
        }

        try
        {
            var buffer = new StringBuilder(512);
            return NativeMethods.SHLoadIndirectString(source, buffer, buffer.Capacity, IntPtr.Zero) == 0 && buffer.Length > 0
                ? buffer.ToString()
                : null;
        }
        catch
        {
            return null;
        }
    }

    // ---------- Scheduled tasks ----------

    /// <summary>
    /// Tasks with a sign-in or boot trigger, through the Task Scheduler COM service.
    /// The \Microsoft folder is skipped: it only holds Windows' own tasks.
    /// </summary>
    private static void AddScheduledTaskEntries(List<StartupEntry> entries)
    {
        try
        {
            dynamic? service = ConnectScheduler();
            if (service is null)
            {
                return;
            }

            AddTasksFromFolder(entries, service.GetFolder("\\"));
        }
        catch
        {
            // Without the scheduler the other entries are still shown.
        }
    }

    private static void AddTasksFromFolder(List<StartupEntry> entries, dynamic folder)
    {
        string folderPath = (string)folder.Path;
        if (string.Equals(folderPath, @"\Microsoft", StringComparison.OrdinalIgnoreCase)
            || folderPath.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            dynamic tasks = folder.GetTasks(1); // TASK_ENUM_HIDDEN: hidden tasks too.
            int count = (int)tasks.Count;
            for (int i = 1; i <= count; i++)
            {
                try
                {
                    AddTask(entries, tasks.Item(i));
                }
                catch
                {
                    // A task that cannot be read is skipped.
                }
            }
        }
        catch
        {
            // A folder without read permission is skipped.
        }

        try
        {
            dynamic folders = folder.GetFolders(0);
            int count = (int)folders.Count;
            for (int i = 1; i <= count; i++)
            {
                AddTasksFromFolder(entries, folders.Item(i));
            }
        }
        catch
        {
            // Subfolders that cannot be read are skipped.
        }
    }

    private static void AddTask(List<StartupEntry> entries, dynamic task)
    {
        dynamic definition = task.Definition;

        string? when = null;
        dynamic triggers = definition.Triggers;
        int triggerCount = (int)triggers.Count;
        for (int i = 1; i <= triggerCount; i++)
        {
            int type = (int)triggers.Item(i).Type;
            if (type == TriggerLogon)
            {
                when = "Scheduled task (at sign-in)";
                break;
            }

            if (type == TriggerBoot)
            {
                when ??= "Scheduled task (at boot)";
            }
        }

        if (when is null)
        {
            return;
        }

        string command = "";
        dynamic actions = definition.Actions;
        int actionCount = (int)actions.Count;
        for (int i = 1; i <= actionCount; i++)
        {
            dynamic action = actions.Item(i);
            if ((int)action.Type == 0) // TASK_ACTION_EXEC
            {
                string path = (string)(action.Path ?? "");
                string arguments = (string)(action.Arguments ?? "");
                command = path.Contains(' ') && !path.StartsWith('"') ? "\"" + path + "\"" : path;
                if (arguments.Length > 0)
                {
                    command += " " + arguments;
                }

                break;
            }
        }

        entries.Add(new StartupEntry
        {
            Name = (string)task.Name,
            Command = command,
            Source = when,
            Kind = StartupKind.ScheduledTask,
            TaskPath = (string)task.Path,
        });
    }

    private static dynamic? ConnectScheduler()
    {
        Type? type = Type.GetTypeFromProgID("Schedule.Service");
        if (type is null)
        {
            return null;
        }

        dynamic? service = Activator.CreateInstance(type);
        service?.Connect();
        return service;
    }

    private static dynamic? GetTask(string path)
    {
        try
        {
            dynamic? service = ConnectScheduler();
            return service?.GetFolder("\\").GetTask(path);
        }
        catch
        {
            return null;
        }
    }
}

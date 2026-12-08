using System;
using System.IO;
using DeskDecor;

internal static class SettingsStoreRegression
{
    private static void Expect(bool condition, string message)
    { if (!condition) throw new Exception(message); }

    private static AppSettings WithTitle(string title)
    {
        return new AppSettings { Group = new GroupLayout { Title = title, X = 31, Y = 47, Width = 320, Height = 240 } };
    }

    private static void ExpectBytes(string path, byte[] expected, string message)
    {
        Expect(File.Exists(path) && Convert.ToBase64String(File.ReadAllBytes(path)) == Convert.ToBase64String(expected), message);
    }

    private static void ExpectPreserved(string path, byte[] expected)
    {
        string[] copies = Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + ".corrupt-*.xml");
        Expect(copies.Length == 1, "Each damaged file must be preserved once, without accumulating copies on ordinary saves");
        ExpectBytes(copies[0], expected, "Preserved corruption must retain every original byte for manual recovery");
    }

    private static void SaveAfterBothCopiesAreCorrupt(string root)
    {
        string path = Path.Combine(root, "both-corrupt.xml");
        byte[] primary = { 0xff, 0x00, 0x3c, 0x62, 0x61, 0x64, 0x3e };
        byte[] backup = System.Text.Encoding.UTF8.GetBytes("<also-broken>\u4e2d\u6587");
        File.WriteAllBytes(path, primary);
        File.WriteAllBytes(path + ".bak", backup);
        string warning;
        bool recovered;
        AppSettings fallback = SettingsStore.Load(path, out warning, out recovered);
        Expect(!recovered && !string.IsNullOrEmpty(warning), "Both corrupt copies must load fallback settings with a warning");
        fallback.Group.Title = "fallback edit";
        SettingsStore.Save(path, fallback);
        ExpectPreserved(path, primary);
        ExpectBytes(path + ".bak", backup, "Saving fallback settings must leave the damaged backup available");
        Expect(SettingsStore.Load(path).Group.Title == "fallback edit", "Fallback edits must still save successfully");
        SettingsStore.Save(path, WithTitle("second edit"));
        ExpectPreserved(path + ".bak", backup);
        Expect(SettingsStore.Load(path + ".bak").Group.Title == "fallback edit", "The first valid fallback must become the next rolling backup");
        SettingsStore.Save(path, WithTitle("third edit"));
        ExpectPreserved(path, primary);
        ExpectPreserved(path + ".bak", backup);
        Expect(SettingsStore.Load(path).Group.Title == "third edit" && SettingsStore.Load(path + ".bak").Group.Title == "second edit",
            "Ordinary rolling saves must resume after both damaged copies have been preserved");
        Console.WriteLine("PASS: fallback edits preserve both damaged files byte-for-byte across successive saves");
    }

    private static void CorruptPrimaryMustNotReplaceValidBackup(string root)
    {
        foreach (bool preserveBackup in new[] { false, true })
        {
            string path = Path.Combine(root, "invalid-primary-" + preserveBackup + ".xml");
            SettingsStore.Save(path, WithTitle("last known good"));
            SettingsStore.Save(path, WithTitle("previous primary"));
            byte[] backup = File.ReadAllBytes(path + ".bak");
            // Valid XML with an invalid entry exercises semantic validation too.
            byte[] damaged = System.Text.Encoding.UTF8.GetBytes(
                "<AppSettings><Items><DesktopItem><Name>missing path</Name></DesktopItem></Items></AppSettings>");
            File.WriteAllBytes(path, damaged);
            SettingsStore.Save(path, WithTitle("new edit"), preserveBackup);
            ExpectPreserved(path, damaged);
            ExpectBytes(path + ".bak", backup, "An invalid primary must never overwrite the last valid backup");
            Expect(SettingsStore.Load(path).Group.Title == "new edit", "A replacement for invalid settings must be readable");
        }
        Console.WriteLine("PASS: semantically invalid primary settings cannot displace a valid backup");
    }

    private static void LockedFilesMustNotBeTreatedAsCorrupt(string root)
    {
        foreach (bool lockBackup in new[] { false, true })
        {
            string path = Path.Combine(root, "locked-" + lockBackup + ".xml");
            SettingsStore.Save(path, WithTitle("backup"));
            SettingsStore.Save(path, WithTitle("primary"));
            byte[] primary = File.ReadAllBytes(path), backup = File.ReadAllBytes(path + ".bak");
            using (FileStream locked = File.Open(lockBackup ? path + ".bak" : path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                bool failed = false;
                try { SettingsStore.Save(path, WithTitle("must fail")); }
                catch (IOException) { failed = true; }
                Expect(failed, "A temporarily unreadable primary or backup must report a save failure");
            }
            ExpectBytes(path, primary, "An I/O failure must preserve the primary configuration");
            ExpectBytes(path + ".bak", backup, "An I/O failure must preserve the backup configuration");
            Expect(!File.Exists(path + ".tmp"), "An I/O failure must remove the serialized temporary file");
            Expect(Directory.GetFiles(root, Path.GetFileName(path) + "*.corrupt-*.xml").Length == 0,
                "Locked files must not be archived as damaged contents");
        }
        Console.WriteLine("PASS: locked primary and backup files fail safely without being classified as corruption");
    }

    private static bool HasPreservedContents(string path, string contents)
    {
        return Array.Exists(Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + ".corrupt-*.xml"),
            file => File.ReadAllText(file) == contents);
    }

    public static void Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "DeskDecor-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "DeskDecor.settings.xml");
        try
        {
            var legacy = new AppSettings { Group = new GroupLayout { Title = "旧版" } };
            legacy.Items.Add(new DesktopItem("C:\\legacy.txt", 10, 20));
            legacy.Normalize();
            Expect(legacy.Groups.Count == 1 && legacy.Items[0].GroupId == legacy.Group.Id &&
                legacy.ActiveGroupId == legacy.Group.Id,
                "Legacy single-group settings must migrate entries and the active group without loss");

            GroupLayout extraGroup = new GroupLayout { Title = "文档" };
            legacy.Groups.Add(extraGroup);
            legacy.Items[0].GroupId = extraGroup.Id;
            legacy.ActiveGroupId = extraGroup.Id;
            legacy.Normalize();
            Expect(legacy.Groups.Count == 2 && legacy.Items[0].GroupId == extraGroup.Id && legacy.ActiveGroupId == extraGroup.Id,
                "Multiple groups and their entry assignments must survive normalization");

            SettingsStore.Save(path, WithTitle("first"));
            SettingsStore.Save(path, WithTitle("second"));
            string warning;
            bool recovered;
            AppSettings loaded = SettingsStore.Load(path, out warning, out recovered);
            Expect(loaded.Group.Title == "second" && !recovered && warning == null,
                "A valid primary configuration must load without a warning");
            loaded = SettingsStore.Load(path + ".bak", out warning, out recovered);
            Expect(loaded.Group.Title == "first", "A successful replacement must retain the previous configuration as backup");

            File.Delete(path);
            loaded = SettingsStore.Load(path, out warning, out recovered);
            Expect(recovered && loaded.Group.Title == "first" && File.Exists(path) && !string.IsNullOrEmpty(warning),
                "A missing primary configuration must recover from and preserve its valid backup");

            File.WriteAllText(path, "<broken>");
            byte[] damagedBeforeRecovery = File.ReadAllBytes(path);
            loaded = SettingsStore.Load(path, out warning, out recovered);
            Expect(recovered && loaded.Group.Title == "first" && !string.IsNullOrEmpty(warning),
                "A corrupt primary must recover the last valid backup and report it");
            ExpectPreserved(path, damagedBeforeRecovery);
            Expect(!File.Exists(path + ".recover.tmp"), "Successful recovery must remove its temporary file");
            Expect(HasPreservedContents(path, "<broken>"),
                "Repairing a corrupt primary from backup must retain its original bytes separately");
            loaded = SettingsStore.Load(path, out warning, out recovered);
            Expect(!recovered && loaded.Group.Title == "first", "Backup recovery must repair the primary configuration");

            string backupBefore = File.ReadAllText(path + ".bak");
            SettingsStore.Save(path, WithTitle("recovered change"), true);
            Expect(File.ReadAllText(path + ".bak") == backupBefore,
                "The known-good recovery backup must survive the first save after recovery");
            SettingsStore.Save(path, WithTitle("latest"));
            loaded = SettingsStore.Load(path + ".bak", out warning, out recovered);
            Expect(loaded.Group.Title == "recovered change",
                "Subsequent successful saves must advance the backup to the previous primary");

            byte[] original = File.ReadAllBytes(path);
            using (FileStream locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                bool failed = false;
                try { SettingsStore.Save(path, WithTitle("must not replace locked configuration")); }
                catch (IOException) { failed = true; }
                Expect(failed, "Replacing a configuration held by another reader must report failure");
            }
            byte[] afterFailure = File.ReadAllBytes(path);
            Expect(Convert.ToBase64String(original) == Convert.ToBase64String(afterFailure),
                "A failed replacement must leave the previous primary intact");
            Expect(!File.Exists(path + ".tmp"), "A failed replacement must clean up its temporary file");

            File.WriteAllText(path, "<damaged-primary-after-recovery>");
            File.WriteAllText(path + ".bak", "<also-broken>");
            string damagedPrimary = File.ReadAllText(path);
            string damagedBackup = File.ReadAllText(path + ".bak");
            loaded = SettingsStore.Load(path, out warning, out recovered);
            Expect(!recovered && loaded.Items.Count == 0 && !string.IsNullOrEmpty(warning),
                "When both copies are damaged, loading must return defaults with an explicit warning");
            Expect(File.ReadAllText(path) == damagedPrimary && File.ReadAllText(path + ".bak") == damagedBackup,
                "Damaged configuration files must be preserved for manual recovery");
            SettingsStore.Save(path, WithTitle("first fallback edit"));
            Expect(HasPreservedContents(path, damagedPrimary) && File.ReadAllText(path + ".bak") == damagedBackup,
                "The first fallback edit must preserve damaged primary bytes and leave the backup untouched");
            SettingsStore.Save(path, WithTitle("second fallback edit"));
            SettingsStore.Save(path, WithTitle("third fallback edit"));
            Expect(HasPreservedContents(path, damagedPrimary) && HasPreservedContents(path + ".bak", damagedBackup),
                "Repeated saves must retain both damaged originals outside the rolling backup");
            Expect(SettingsStore.Load(path).Group.Title == "third fallback edit" &&
                SettingsStore.Load(path + ".bak").Group.Title == "second fallback edit",
                "Normal rolling saves must resume after damaged contents have been preserved");

            string noBackup = Path.Combine(root, "no-backup.xml");
            File.WriteAllText(noBackup, "<unrecoverable-without-backup>");
            loaded = SettingsStore.Load(noBackup, out warning, out recovered);
            SettingsStore.Save(noBackup, loaded);
            SettingsStore.Save(noBackup, WithTitle("new settings"));
            Expect(HasPreservedContents(noBackup, "<unrecoverable-without-backup>"),
                "A damaged primary without a backup must remain recoverable after multiple saves");

            string missing = Path.Combine(root, "missing-primary.xml");
            File.WriteAllText(missing + ".bak", "<damaged-only-backup>");
            loaded = SettingsStore.Load(missing, out warning, out recovered);
            SettingsStore.Save(missing, loaded);
            SettingsStore.Save(missing, WithTitle("next edit"));
            Expect(HasPreservedContents(missing + ".bak", "<damaged-only-backup>"),
                "A damaged backup beside a missing primary must be preserved before backup rotation");

            string invalid = Path.Combine(root, "invalid-content.xml");
            string invalidContents = "<AppSettings><Items><DesktopItem><Path /></DesktopItem></Items></AppSettings>";
            File.WriteAllText(invalid, invalidContents);
            SettingsStore.Save(invalid, WithTitle("replacement"));
            Expect(HasPreservedContents(invalid, invalidContents),
                "Structurally invalid settings must be preserved as well as malformed XML");

            string lockedPath = Path.Combine(root, "locked.xml");
            File.WriteAllText(lockedPath, "<locked-damaged-primary>");
            using (FileStream locked = new FileStream(lockedPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                bool failed = false;
                try { SettingsStore.Save(lockedPath, WithTitle("must not replace unreadable file")); }
                catch (IOException) { failed = true; }
                Expect(failed, "A temporary access failure must stop saving instead of replacing the unreadable file");
            }
            Expect(File.ReadAllText(lockedPath) == "<locked-damaged-primary>" &&
                Directory.GetFiles(root, "locked.xml.corrupt-*.xml").Length == 0 && !File.Exists(lockedPath + ".tmp"),
                "An inaccessible primary must retain its original bytes without being classified as corrupt");

            // The temporary save fits the Framework path limit, but its preservation
            // name does not. This makes the copy fail without changing any ACLs.
            string longPath = Path.Combine(root, new string('p', 240 - root.Length - 5) + ".xml");
            File.WriteAllText(longPath, "<preservation-copy-must-succeed-first>");
            bool copyFailed = false;
            try { SettingsStore.Save(longPath, WithTitle("must not overwrite without a preserved copy")); }
            catch (PathTooLongException) { copyFailed = true; }
            Expect(copyFailed && File.ReadAllText(longPath) == "<preservation-copy-must-succeed-first>" &&
                !File.Exists(longPath + ".tmp"),
                "A failed preservation copy must leave the damaged primary untouched and remove the temporary save");
            Console.WriteLine("PASS: atomic replacement, rolling backup, backup recovery, recovery-backup retention and failure preservation");
            Console.WriteLine("PASS: damaged originals survive recovery and repeated saves; unreadable files and failed preservation stay intact");
            SaveAfterBothCopiesAreCorrupt(root);
            CorruptPrimaryMustNotReplaceValidBackup(root);
            LockedFilesMustNotBeTreatedAsCorrupt(root);
        }
        finally { Directory.Delete(root, true); }
    }
}

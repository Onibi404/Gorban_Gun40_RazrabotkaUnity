using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class NorthernPostBuildingsCleanup
{
    private const string Buildings = "Assets/Buildings/";
    private static readonly HashSet<string> CandidateExtensions = new HashSet<string>(
        new[] { ".fbx", ".obj", ".blend", ".mesh", ".png", ".jpg", ".jpeg", ".tif", ".tiff",
            ".tga", ".psd", ".exr", ".dds", ".bmp", ".hdr", ".webp", ".mat", ".prefab",
            ".asset", ".anim", ".controller", ".overridecontroller", ".wav", ".mp3", ".ogg" },
        StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> TextExtensions = new HashSet<string>(
        new[] { ".unity", ".prefab", ".asset", ".mat", ".meta", ".controller", ".anim",
            ".json", ".xml", ".txt", ".yaml", ".yml", ".cs", ".asmdef", ".asmref",
            ".shadergraph", ".shadersubgraph", ".shader", ".compute", ".hlsl", ".uxml", ".uss",
            ".playable", ".overridecontroller", ".preset", ".inputactions" },
        StringComparer.OrdinalIgnoreCase);
    private static readonly Regex GuidPattern = new Regex(@"\b[0-9a-fA-F]{32}\b", RegexOptions.Compiled);
    private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;

    [MenuItem("Tools/Northern Post/Check and quarantine unused building assets")]
    private static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
        {
            EditorUtility.DisplayDialog("Northern Post", "Exit Play Mode and wait for compilation.", "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        AssetDatabase.SaveAssets();
        string root = Directory.GetParent(Application.dataPath).FullName;
        string backup = Path.Combine(Directory.GetParent(root).FullName,
            Path.GetFileName(root) + "_BuildingsBackup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
        try
        {
            if (!AssetDatabase.IsValidFolder("Assets/Buildings"))
                throw new InvalidOperationException("Assets/Buildings was not found. Open the complete working project.");
            string[] assets = AssetDatabase.GetAllAssetPaths()
                .Where(p => p.StartsWith("Assets/", StringComparison.Ordinal) && !AssetDatabase.IsValidFolder(p) &&
                            File.Exists(FullPath(root, p))).ToArray();
            if (!assets.Any(p => p.EndsWith("/Game_Simple.unity", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Required scene not found: Game_Simple");

            var candidates = new HashSet<string>(assets.Where(p => p.StartsWith(Buildings, StringComparison.Ordinal) &&
                CandidateExtensions.Contains(Path.GetExtension(p)) && File.Exists(FullPath(root, p) + ".meta")),
                PathComparer);
            // Everything outside the target folder remains a root, not only the two scenes.
            // Non-candidate files (scripts, shaders, notices, unknown types) are roots as well.
            var roots = new HashSet<string>(assets.Where(p => !candidates.Contains(p)), PathComparer);
            foreach (string p in candidates)
            {
                string s = "/" + p;
                var importer = AssetImporter.GetAtPath(p);
                if (s.IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    s.IndexOf("/StreamingAssets/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (importer != null && !string.IsNullOrEmpty(importer.assetBundleName)))
                    roots.Add(p);
            }

            // Preserve explicit GUID references in text, including Addressables settings and custom config.
            // Fail closed on explicit runtime building-path lookups, which need manual review.
            var byGuid = candidates.ToDictionary(p => AssetDatabase.AssetPathToGUID(p), p => p,
                StringComparer.OrdinalIgnoreCase);
            var guidEdges = new Dictionary<string, HashSet<string>>(PathComparer);
            var dynamicRisk = new List<string>();
            foreach (string top in new[] { "Assets", "ProjectSettings", "Packages" })
            {
                string folder = Path.Combine(root, top);
                if (!Directory.Exists(folder)) continue;
                foreach (string absolute in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                {
                    if (!TextExtensions.Contains(Path.GetExtension(absolute))) continue;
                    string path = absolute.Substring(root.Length + 1).Replace('\\', '/');
                    string owner = path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)
                        ? path.Substring(0, path.Length - 5) : path;
                    // Ignore this tool itself, including its constant target path.
                    if (path.EndsWith("/NorthernPostBuildingsCleanup.cs", StringComparison.OrdinalIgnoreCase)) continue;
                    if (new FileInfo(absolute).Length > 64L * 1024 * 1024)
                    {
                        if (path.StartsWith("ProjectSettings/", StringComparison.Ordinal) ||
                            path.StartsWith("Packages/", StringComparison.Ordinal) ||
                            path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                            dynamicRisk.Add("Large config not scanned: " + path);
                        continue;
                    }
                    string data = File.ReadAllText(absolute);
                    foreach (Match m in GuidPattern.Matches(data))
                    {
                        string target;
                        if (!byGuid.TryGetValue(m.Value, out target) ||
                            string.Equals(target, owner, StringComparison.OrdinalIgnoreCase)) continue;
                        if (!candidates.Contains(owner)) roots.Add(target);
                        else
                        {
                            HashSet<string> edges;
                            if (!guidEdges.TryGetValue(owner, out edges))
                                guidEdges[owner] = edges = new HashSet<string>(PathComparer);
                            edges.Add(target);
                        }
                    }
                    if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                        !path.Contains("/Editor/") &&
                        data.IndexOf("Assets/Buildings", StringComparison.OrdinalIgnoreCase) >= 0)
                        dynamicRisk.Add("Runtime source mentions building asset path: " + path);
                }
            }

            var kept = new HashSet<string>(roots, PathComparer);
            // Close both Unity serialized object dependencies and manually discovered GUID edges.
            var frontier = roots.Where(p => p.StartsWith("Assets/", StringComparison.Ordinal)).ToArray();
            while (frontier.Length > 0)
            {
                var newlyKept = new HashSet<string>(PathComparer);
                foreach (string p in AssetDatabase.GetDependencies(frontier, true))
                    if (kept.Add(p)) newlyKept.Add(p);
                foreach (string p in frontier.Concat(newlyKept.ToArray()))
                {
                    HashSet<string> edges;
                    if (!guidEdges.TryGetValue(p, out edges)) continue;
                    foreach (string target in edges)
                        if (kept.Add(target)) newlyKept.Add(target);
                }
                frontier = newlyKept.Where(p => p.StartsWith("Assets/", StringComparison.Ordinal)).ToArray();
            }

            var remove = candidates.Where(p => !kept.Contains(p)).OrderBy(p => p, PathComparer)
                .ToArray();
            long bytes = remove.Sum(p => new FileInfo(FullPath(root, p)).Length);
            long total = candidates.Sum(p => new FileInfo(FullPath(root, p)).Length);
            Directory.CreateDirectory(backup);
            string report = Path.Combine(backup, "BuildingsCleanupReport.txt");
            var log = new StringBuilder();
            log.AppendLine("Northern Post - Building asset dependency audit");
            log.AppendLine("Project: " + root);
            log.AppendLine("Candidate size: " + Format(total));
            log.AppendLine("Quarantine proposal: " + remove.Length + " assets, " + Format(bytes));
            log.AppendLine("Protected candidates: " + (candidates.Count - remove.Length));
            log.AppendLine("Backup: " + backup);
            log.AppendLine("Static analysis cannot prove runtime lookups are safe. Test the menu, Game_Simple and all enabled build scenes.");
            if (dynamicRisk.Count > 0)
                log.AppendLine("REVIEW REQUIRED:\n" + string.Join("\n", dynamicRisk));
            log.AppendLine("\nPROPOSED QUARANTINE:");
            foreach (string p in remove) log.AppendLine(Format(new FileInfo(FullPath(root, p)).Length) + "  " + p);
            log.AppendLine("\nRETAINED:");
            foreach (string p in candidates.Where(kept.Contains).OrderBy(p => p, PathComparer)) log.AppendLine(p);
            File.WriteAllText(report, log.ToString());

            if (dynamicRisk.Count != 0 || remove.Length == 0)
            {
                EditorUtility.DisplayDialog("Northern Post",
                    (dynamicRisk.Count > 0 ? "Dynamic path or config risk detected. Nothing moved." :
                        "No safely removable building assets found.") + "\n\nReport:\n" + report, "OK");
                EditorUtility.RevealInFinder(report);
                return;
            }
            if (!EditorUtility.DisplayDialog("Northern Post",
                "Proposed quarantine: " + remove.Length + " assets (" + Format(bytes) +
                ").\n\nAll original files and .meta files will be moved to a sibling backup folder. " +
                "Nothing is permanently deleted. Test both scenes before committing.\n\nProceed?",
                "Move to backup", "Cancel"))
            {
                EditorUtility.RevealInFinder(report);
                return;
            }

            var moved = new List<KeyValuePair<string, string>>();
            AssetDatabase.DisallowAutoRefresh();
            try
            {
                foreach (string p in remove)
                {
                    MoveFile(FullPath(root, p), FullPath(backup, p), moved);
                    MoveFile(FullPath(root, p) + ".meta", FullPath(backup, p) + ".meta", moved);
                }
            }
            catch
            {
                foreach (var pair in moved.AsEnumerable().Reverse())
                    if (File.Exists(pair.Value) && !File.Exists(pair.Key)) File.Move(pair.Value, pair.Key);
                throw;
            }
            finally
            {
                AssetDatabase.AllowAutoRefresh();
                AssetDatabase.Refresh();
            }
            File.AppendAllText(report, "\nQUARANTINE COMPLETE. Moved " + remove.Length + " assets and their meta files.\n");
            EditorUtility.DisplayDialog("Northern Post", "Moved " + Format(bytes) +
                " to backup. Test both scenes.\n\n" + backup, "OK");
            EditorUtility.RevealInFinder(report);
        }
        catch (Exception ex)
        {
            Debug.LogError("Northern Post cleanup stopped: " + ex);
            EditorUtility.DisplayDialog("Northern Post", "Cleanup stopped. Review Console and backup:\n" +
                ex.Message + "\n" + backup, "OK");
        }
    }

    private static string FullPath(string root, string path)
    {
        return Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
    }

    private static void MoveFile(string from, string to, List<KeyValuePair<string, string>> moved)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to));
        File.Move(from, to);
        moved.Add(new KeyValuePair<string, string>(from, to));
    }

    private static string Format(long bytes) { return (bytes / (1024d * 1024d)).ToString("F1") + " MiB"; }
}

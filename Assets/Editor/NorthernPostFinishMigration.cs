#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class NorthernPostFinishMigration
{
    const string GameScene = "Assets/Scenes/Game_Simple.unity";
    const string MenuScene = "Assets/Scenes/Menu.unity";
    const string TerrainFolder = "Assets/TerrainDemoScene_URP";
    const string Destination = "Assets/NorthernPost/Environment";
    const string NoticeName = "Assets/NorthernPost/Terrain_ThirdPartyNotices.txt";

    static readonly string[] MinimapObjects =
    {
        "UI/BottomUI/Minimap",
        "Player/Main Camera/MinimapDrawer",
        "Player/Main Camera/FogOfWarCamera",
        "MinimapCamera"
    };

    sealed class State
    {
        public string Root, Backup, Report;
        public readonly List<string> Deleted = new List<string>();
        public readonly List<string> Moved = new List<string>();
        public readonly List<string> Protected = new List<string>();
        public readonly List<string> Errors = new List<string>();
        public int GravityEnabled, AlreadyEnabled, RigidbodyMissing, KinematicCharacters;
    }

    [MenuItem("Tools/Northern Post/FINAL - Remove minimap, migrate terrain, check Rigidbody")]
    public static void Execute()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
        {
            EditorUtility.DisplayDialog("Northern Post", "Exit Play mode and wait for compilation.", "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GameScene) == null ||
            AssetDatabase.LoadAssetAtPath<SceneAsset>(MenuScene) == null)
        {
            EditorUtility.DisplayDialog("Northern Post", "Menu or Game_Simple scene was not found. No changes were made.", "OK");
            return;
        }
        if (!EditorUtility.DisplayDialog("Northern Post — final changes",
            "This single command will:\n" +
            "1) remove unused minimap objects only if no retained script references them;\n" +
            "2) move referenced TerrainDemoScene_URP assets while preserving GUIDs, and remove the old folder only when it is safe;\n" +
            "3) enable the Use Gravity checkbox for existing character Rigidbodies, WITHOUT changing Is Kinematic.\n\n" +
            "A recovery copy will be created outside the project. Real gravity does not affect a kinematic Rigidbody.\n\n" +
            "The script was not tested in your current Unity Editor; check Play mode after running.",
            "Back up and apply", "Cancel")) return;

        var s = new State();
        s.Root = Path.GetDirectoryName(Application.dataPath);
        var parent = Directory.GetParent(s.Root);
        if (parent == null) { Debug.LogError("Northern Post: project parent not found"); return; }
        s.Backup = Path.Combine(parent.FullName, "NorthernPost_MigrationBackup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        s.Report = Path.Combine(s.Root, "NorthernPost_Migration_Report.txt");
        try
        {
            Directory.CreateDirectory(s.Backup);
            BackupFile(GameScene, s);
            BackupFile(MenuScene, s);
            BackupFile("ProjectSettings/GraphicsSettings.asset", s);
            BackupFile("ProjectSettings/QualitySettings.asset", s);
            // Preserve the entire old terrain package before any MoveAsset/DeleteAsset call.
            if (AssetDatabase.IsValidFolder(TerrainFolder)) BackupFolder(TerrainFolder, s);
        }
        catch (Exception e)
        {
            EditorUtility.DisplayDialog("Northern Post", "Backup failed. Nothing changed.\n" + e.Message, "OK");
            return;
        }

        try
        {
            EditorUtility.DisplayProgressBar("Northern Post", "1/3 — Minimap and physics", .15f);
            UpdateScene(s);
            EditorUtility.DisplayProgressBar("Northern Post", "2/3 — Preserve asset dependencies", .45f);
            MigrateTerrain(s);
            EditorUtility.DisplayProgressBar("Northern Post", "3/3 — Final check", .9f);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }
        catch (Exception e)
        {
            s.Errors.Add("Interrupted: " + e);
            Debug.LogError("Northern Post migration interrupted: " + e + "\nBackup: " + s.Backup);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            WriteReport(s);
            EditorUtility.RevealInFinder(s.Report);
            EditorUtility.DisplayDialog("Northern Post — migration finished",
                "Minimap objects removed: " + s.Deleted.Count +
                "\nTerrain assets moved: " + s.Moved.Count +
                "\nRigidbody Use Gravity enabled: " + s.GravityEnabled +
                "\nProtected / skipped: " + s.Protected.Count +
                "\nErrors: " + s.Errors.Count +
                "\n\nBackup: " + s.Backup +
                "\nReport: " + s.Report +
                "\n\nTest Game_Simple, Menu, unit selection, patrol, combat, and resource delivery.", "OK");
        }
    }

    static void UpdateScene(State s)
    {
        var scene = EditorSceneManager.OpenScene(GameScene, OpenSceneMode.Single);
        var roots = AllObjects(scene);
        var candidates = new HashSet<GameObject>();
        foreach (var path in MinimapObjects)
        {
            var go = roots.FirstOrDefault(x => ScenePath(x) == path);
            if (go != null) candidates.Add(go);
            else s.Protected.Add("Already absent: " + path);
        }

        // Drop candidates that still have references from non-minimap scripts/components.
        bool changed;
        do
        {
            changed = false;
            foreach (var candidate in candidates.ToArray())
            {
                string reason = RetainedReference(roots, candidate, candidates);
                if (reason == null) continue;
                s.Protected.Add("Minimap object retained: " + ScenePath(candidate) + " <- " + reason);
                candidates.Remove(candidate);
                changed = true;
            }
        } while (changed);

        foreach (var candidate in candidates.OrderByDescending(c => ScenePath(c).Length).ToArray())
        {
            if (candidate == null) continue;
            var path = ScenePath(candidate);
            // A root may contain an already-deleted child after the first deletion.
            UnityEngine.Object.DestroyImmediate(candidate);
            s.Deleted.Add(path);
        }

        // Change only the Gravity setting. NavMesh-driven objects keep their existing
        // Is Kinematic flag; changing it would make both physics and navigation drive them.
        foreach (var go in AllObjects(scene))
        {
            bool character = go.name.StartsWith("CourseSoldier_", StringComparison.Ordinal) ||
                             go.GetComponents<MonoBehaviour>().Any(m => m != null &&
                               (m.GetType().Name == "EnemyController" || InheritsFrom(m.GetType(), "BaseUnit")));
            if (!character) continue;
            var rb = go.GetComponent<Rigidbody>();
            if (rb == null)
            {
                s.RigidbodyMissing++;
                s.Protected.Add("Character has no Rigidbody; not added blindly: " + ScenePath(go));
                continue;
            }
            if (rb.isKinematic) s.KinematicCharacters++;
            if (rb.useGravity) { s.AlreadyEnabled++; continue; }
            rb.useGravity = true;
            EditorUtility.SetDirty(rb);
            s.GravityEnabled++;
        }
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new IOException("Could not save Game_Simple; restore scene from the backup");
    }

    static bool InheritsFrom(Type t, string typeName)
    {
        while (t != null) { if (t.Name == typeName) return true; t = t.BaseType; }
        return false;
    }

    static List<GameObject> AllObjects(Scene scene)
    {
        var list = new List<GameObject>();
        foreach (var root in scene.GetRootGameObjects())
            foreach (var child in root.GetComponentsInChildren<Transform>(true)) list.Add(child.gameObject);
        return list;
    }

    static string ScenePath(GameObject go)
    {
        string name = go.name;
        for (Transform t = go.transform.parent; t != null; t = t.parent) name = t.name + "/" + name;
        return name;
    }

    static bool Within(GameObject go, HashSet<GameObject> roots)
    {
        foreach (var r in roots)
            if (r != null && (go == r || go.transform.IsChildOf(r.transform))) return true;
        return false;
    }

    static string RetainedReference(List<GameObject> all, GameObject target, HashSet<GameObject> removing)
    {
        foreach (var source in all)
        {
            if (source == null || Within(source, removing)) continue;
            foreach (var component in source.GetComponents<Component>())
            {
                if (component == null) continue;
                // Transform.m_Children and RectTransform's equivalent are structural parent links,
                // not functional dependencies on the minimap child.
                if (component is Transform) continue;
                try
                {
                    var data = new SerializedObject(component);
                    var prop = data.GetIterator();
                    if (!prop.Next(true)) continue;
                    do
                    {
                        if (prop.propertyType != SerializedPropertyType.ObjectReference) continue;
                        var reference = prop.objectReferenceValue;
                        var targetGo = reference as GameObject;
                        if (targetGo == null && reference is Component)
                            targetGo = ((Component)reference).gameObject;
                        if (targetGo != null && (targetGo == target || targetGo.transform.IsChildOf(target.transform)))
                            return ScenePath(source) + "/" + component.GetType().Name + "." + prop.propertyPath;
                    } while (prop.Next(true));
                }
                catch (Exception e)
                {
                    return "Uninspectable component at " + ScenePath(source) + ": " + e.GetType().Name;
                }
            }
        }
        return null;
    }

    static void MigrateTerrain(State s)
    {
        if (!AssetDatabase.IsValidFolder(TerrainFolder))
        {
            s.Protected.Add("TerrainDemoScene_URP folder is already absent");
            return;
        }
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { GameScene, MenuScene };
        foreach (string path in AssetDatabase.GetAllAssetPaths())
            if (path.StartsWith("Assets/Resources/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("Assets/Events/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("Assets/StreamingAssets/", StringComparison.OrdinalIgnoreCase)) roots.Add(path);

        foreach (var settings in new[]
        {
            "ProjectSettings/GraphicsSettings.asset", "ProjectSettings/QualitySettings.asset",
            "ProjectSettings/EditorBuildSettings.asset", "ProjectSettings/ProjectSettings.asset"
        })
        {
            var absolute = Path.Combine(s.Root, settings);
            if (!File.Exists(absolute)) continue;
            var data = File.ReadAllText(absolute);
            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(data, @"guid:\s*([a-fA-F0-9]{32})"))
            {
                var path = AssetDatabase.GUIDToAssetPath(match.Groups[1].Value);
                if (!string.IsNullOrEmpty(path) && path.StartsWith("Assets/", StringComparison.Ordinal)) roots.Add(path);
            }
        }

        var all = AssetDatabase.GetAllAssetPaths()
            .Where(p => p.StartsWith(TerrainFolder + "/", StringComparison.OrdinalIgnoreCase) &&
                        !AssetDatabase.IsValidFolder(p)).ToArray();
        var dependencies = new HashSet<string>(AssetDatabase.GetDependencies(roots.ToArray(), true), StringComparer.OrdinalIgnoreCase);
        dependencies.UnionWith(roots);
        var needed = all.Where(dependencies.Contains).OrderBy(p => p, StringComparer.Ordinal).ToList();
        s.Protected.Add("Terrain assets in folder: " + all.Length + "; statically retained: " + needed.Count);

        // A raw path literal in code could bypass GUID references; moving it could change runtime loading.
        bool hasLiteralPath = AssetDatabase.GetAllAssetPaths()
            .Where(p => p.StartsWith("Assets/", StringComparison.Ordinal) && p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Any(p => ContainsLiteral(p, "TerrainDemoScene_URP", s));
        if (hasLiteralPath)
        {
            s.Protected.Add("Terrain assets NOT moved: literal TerrainDemoScene_URP path found in source code; manual path refactor needed");
            return;
        }

        // Paths to custom HLSL include files can be embedded as strings in ShaderGraphs.
        // Do not relocate an individual such file automatically.
        bool riskyGraph = needed.Any(p =>
            p.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".cginc", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase));
        if (riskyGraph)
        {
            s.Protected.Add("ShaderGraph/custom HLSL assets are in the active dependency set. Migration aborted to avoid breaking embedded include paths.");
            foreach (string p in needed.Where(p => p.Contains("ShaderGraph") || p.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase)))
                s.Protected.Add("Graph dependency: " + p);
            return;
        }

        EnsureFolder(Destination);
        // Required third-party notices are moved with reused package resources.
        string notice = TerrainFolder + "/ThirdPartyNotices.txt";
        if (needed.Count > 0 && AssetDatabase.LoadMainAssetAtPath(notice) != null)
        {
            EnsureFolder("Assets/NorthernPost");
            string noteError = AssetDatabase.MoveAsset(notice, NoticeName);
            if (string.IsNullOrEmpty(noteError)) s.Moved.Add(notice + " => " + NoticeName);
            else { s.Errors.Add("Could not preserve third party notices: " + noteError); return; }
        }

        foreach (var oldPath in needed)
        {
            if (!AssetDatabase.GetAllAssetPaths().Contains(oldPath)) continue;
            if (oldPath.IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                oldPath.IndexOf("/StreamingAssets/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                oldPath.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                oldPath.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase) ||
                oldPath.EndsWith(".asmref", StringComparison.OrdinalIgnoreCase) ||
                oldPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            {
                s.Protected.Add("Possible path/assembly-sensitive asset kept: " + oldPath);
                continue;
            }
            var asset = AssetDatabase.LoadMainAssetAtPath(oldPath);
            if (asset != null && AssetDatabase.GetLabels(asset).Any(l =>
                l.IndexOf("addressable", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                s.Protected.Add("Addressables-labeled asset retained: " + oldPath);
                continue;
            }
            var relative = oldPath.Substring(TerrainFolder.Length + 1);
            var newPath = Destination + "/" + relative;
            EnsureFolder(newPath.Substring(0, newPath.LastIndexOf('/')));
            string guid = AssetDatabase.AssetPathToGUID(oldPath);
            string err = AssetDatabase.ValidateMoveAsset(oldPath, newPath);
            if (!string.IsNullOrEmpty(err)) { s.Errors.Add("Validation failed: " + oldPath + " — " + err); continue; }
            err = AssetDatabase.MoveAsset(oldPath, newPath);
            if (!string.IsNullOrEmpty(err)) s.Errors.Add("Move failed: " + oldPath + " — " + err);
            else if (AssetDatabase.GUIDToAssetPath(guid) != newPath)
                s.Errors.Add("GUID mismatch after move: " + oldPath + " => " + newPath);
            else s.Moved.Add(oldPath + " => " + newPath);
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        // Never delete a package folder when even one active scene/config dependency remains in it.
        var after = new HashSet<string>(AssetDatabase.GetDependencies(roots.ToArray(), true), StringComparer.OrdinalIgnoreCase);
        var remaining = AssetDatabase.GetAllAssetPaths().Where(p =>
            p.StartsWith(TerrainFolder + "/", StringComparison.OrdinalIgnoreCase) &&
            !AssetDatabase.IsValidFolder(p)).ToArray();
        var remainingDeps = remaining.Where(after.Contains).ToArray();
        var sensitive = remaining.Where(p =>
            p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".asmref", StringComparison.OrdinalIgnoreCase) ||
            p.IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            p.IndexOf("/StreamingAssets/", StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        if (remainingDeps.Length > 0 || sensitive.Length > 0 || s.Errors.Count > 0)
        {
            foreach (var p in remainingDeps) s.Protected.Add("Still referenced in old folder: " + p);
            foreach (var p in sensitive) s.Protected.Add("Potential runtime/code asset retained: " + p);
            s.Protected.Add("Old terrain folder preserved; automatic deletion unsafe (remaining: " + remaining.Length + ")");
        }
        else if (AssetDatabase.DeleteAsset(TerrainFolder)) s.Deleted.Add("Entire obsolete folder: " + TerrainFolder);
        else s.Errors.Add("Could not delete the leftover terrain folder");
    }

    static bool ContainsLiteral(string path, string value, State s)
    {
        try
        {
            var full = Path.Combine(s.Root, path);
            return File.Exists(full) && File.ReadAllText(full).IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch (Exception e) { s.Protected.Add("Could not inspect code path " + path + ": " + e.Message); return true; }
    }

    static void EnsureFolder(string path)
    {
        string built = "Assets";
        foreach (var segment in path.Split('/').Skip(1))
        {
            if (string.IsNullOrEmpty(segment)) continue;
            string next = built + "/" + segment;
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(built, segment);
            built = next;
        }
    }

    static void BackupFile(string relative, State s)
    {
        var source = Path.Combine(s.Root, relative);
        if (!File.Exists(source)) return;
        var dest = Path.Combine(s.Backup, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(dest));
        File.Copy(source, dest, true);
        if (File.Exists(source + ".meta")) File.Copy(source + ".meta", dest + ".meta", true);
    }

    static void BackupFolder(string relative, State s)
    {
        var source = Path.Combine(s.Root, relative);
        var dest = Path.Combine(s.Backup, relative);
        Directory.CreateDirectory(dest);
        foreach (var path in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = path.Substring(source.Length).TrimStart(Path.DirectorySeparatorChar);
            var outPath = Path.Combine(dest, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.Copy(path, outPath, true);
        }
        var meta = source + ".meta";
        if (File.Exists(meta)) File.Copy(meta, dest + ".meta", true);
    }

    static void WriteReport(State s)
    {
        var lines = new List<string>
        {
            "NORTHERN POST — THREE FINAL CHANGES", "",
            "Created: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            "Backup: " + s.Backup,
            "Game scene: " + GameScene,
            "Minimap / obsolete objects removed: " + s.Deleted.Count,
            "Terrain assets moved with original GUIDs: " + s.Moved.Count,
            "Rigidbody Use Gravity flags switched on: " + s.GravityEnabled,
            "Rigidbody gravity flags already on: " + s.AlreadyEnabled,
            "Characters with no Rigidbody: " + s.RigidbodyMissing,
            "Characters with Is Kinematic enabled: " + s.KinematicCharacters,
            "Note: Is Kinematic = true means useGravity will NOT create physical falling.",
            "Note: inspect scene and test gameplay + APK; migration was not run inside your Unity Editor.",
            "", "REMOVED", 
        };
        lines.AddRange(s.Deleted);
        lines.Add("\nMOVED / RETAINED UNITY GUID");
        lines.AddRange(s.Moved);
        lines.Add("\nBLOCKED / PROTECTED");
        lines.AddRange(s.Protected);
        lines.Add("\nERRORS");
        lines.AddRange(s.Errors);
        File.WriteAllLines(s.Report, lines, Encoding.UTF8);
        Debug.Log("Northern Post: migration finished. Report: " + s.Report + "; Backup: " + s.Backup);
    }
}
#endif

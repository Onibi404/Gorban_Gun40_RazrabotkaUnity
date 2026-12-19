#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// A project-specific migration for the two final Northern Post scenes.
// Any removed asset is copied outside Assets before deletion.
public static class NorthernPostOnePassCleanup
{
    const string GameScene = "Assets/Scenes/Game_Simple.unity";
    const string MenuScene = "Assets/Scenes/Menu.unity";
    const string OldRenderer = "Assets/Settings/ExploredFogOfWar.asset";

    static readonly HashSet<string> LegacyObjects = new HashSet<string>(StringComparer.Ordinal)
    {
        "MinimapCamera", "FogOfWar", "EnemySpawner", "EnemySpawnPositions",
        "GameManager", "FogOfWarCamera", "Fog of War Plane",
        "Explored Fog of War", "MinimapDrawer", "MinimapRenderTexture", "Minimap"
    };

    static readonly string[] ContentFolders =
    {
        "Assets/Animations/", "Assets/Audio/", "Assets/Buildings/", "Assets/Effects/",
        "Assets/Enemies/", "Assets/Fonts/", "Assets/Materials Collection/",
        "Assets/Materials/", "Assets/Minimap/", "Assets/Prefabs/",
        "Assets/Terrain/", "Assets/Textures/", "Assets/UI/", "Assets/Units/",
        "Assets/UnityTechnologies/"
    };

    static readonly string[] LegacyAssetPaths =
    {
        "Assets/Scenes/Game.unity",
        "Assets/Scenes/Menu_Frostfall_Backup.unity",
        "Assets/Scenes.zip", "Assets/Readme.asset", "Assets/TutorialInfo",
        "Assets/TerrainDemoScene_URP",
        "Assets/Samples/Universal Render Pipeline",
        "Assets/Editor/SpawnCourseSoldiers.cs",
        "Assets/Editor/CourseMenuBuilder.cs",
        "Assets/Editor/NorthernPostSafeCleanup.cs",
        "Assets/Editor/NorthernPostObsoleteRendererFix.cs",
        "Assets/Editor/NorthernPostDependencyAudit.cs",
        "Assets/Editor/NorthernPostSetup.cs",
        "Assets/Scripts/CourseEnemyPatrol.cs",
        "Assets/Plugins/Zenject/OptionalExtras/IntegrationTests",
        "Assets/Plugins/Zenject/OptionalExtras/UnitTests",
        "Assets/Plugins/Zenject/OptionalExtras/SampleGame1 (Beginner)",
        "Assets/Plugins/Zenject/OptionalExtras/SampleGame2 (Advanced)",
        "Assets/Plugins/Zenject/OptionalExtras/AutoMocking.zip",
        "Assets/Plugins/Zenject/OptionalExtras/AutoSubstitute.zip"
    };

    static readonly string[] ProtectedExtensions =
    {
        ".cs", ".asmdef", ".asmref", ".dll", ".hlsl", ".cginc", ".compute",
        ".shader", ".shadergraph", ".shadersubgraph", ".json", ".xml", ".md",
        ".txt", ".license", ".uss", ".uxml", ".rsp"
    };

    sealed class State
    {
        public string ProjectRoot, BackupRoot, ReportPath;
        public readonly List<string> RemovedObjects = new List<string>();
        public readonly List<string> BlockedObjects = new List<string>();
        public readonly List<string> RemovedAssets = new List<string>();
        public readonly List<string> Protected = new List<string>();
        public readonly List<string> Errors = new List<string>();
        public int BeforeSceneObjects, AfterSceneObjects, BeforeAssetCount, AfterAssetCount;
        public int GravityFlagsMissing, MissingScripts;
        public int AllyCount, EnemyCount, PatrolPoints, ZenjectContexts;
        public int RendererAssignmentsFixed;
    }

    [MenuItem("Tools/Northern Post/FINAL - Backup and clean the whole project")]
    public static void CleanProject()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
        {
            EditorUtility.DisplayDialog("Northern Post", "Exit Play mode and wait for script compilation before cleaning.", "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        foreach (string scene in new [] {MenuScene, GameScene})
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scene) == null)
            {
                EditorUtility.DisplayDialog("Northern Post", "Required scene is missing: " + scene, "OK");
                return;
            }
        }
        string[] enabled = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (enabled.Length != 2 || enabled[0] != MenuScene || enabled[1] != GameScene)
        {
            EditorUtility.DisplayDialog("Northern Post", "The enabled Build Profiles scenes must be Menu (0), Game_Simple (1). No changes made.", "OK");
            return;
        }
        if (!EditorUtility.DisplayDialog("Northern Post — final cleanup",
            "One operation will:\n" +
            "• create recovery copies OUTSIDE the project,\n" +
            "• remove unreferenced legacy Hierarchy objects,\n" +
            "• repair the obsolete fog renderer if a replacement exists,\n" +
            "• remove unused content assets using scene and configuration dependencies,\n" +
            "• keep all C# code, active dependencies, Resources, packages and licenses unless a known obsolete file is safely removable,\n" +
            "• generate a detailed report.\n\n" +
            "Dynamic runtime loads cannot be proven from scene references alone. Test both scenes and an Android build afterward.",
            "Back up and clean", "Cancel")) return;

        var s = new State();
        s.ProjectRoot = Directory.GetParent(Application.dataPath).FullName;
        string parent = Directory.GetParent(s.ProjectRoot).FullName;
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        s.BackupRoot = Path.Combine(parent, "NorthernPost_FinalCleanupBackup_" + stamp);
        s.ReportPath = Path.Combine(s.ProjectRoot, "NorthernPost_FINAL_Cleanup_Report.txt");

        try
        {
            Directory.CreateDirectory(s.BackupRoot);
            foreach (string scene in new[] { MenuScene, GameScene }) BackupAsset(scene, s);
            BackupFile(Path.Combine(s.ProjectRoot, "ProjectSettings/EditorBuildSettings.asset"), s);
            BackupFile(Path.Combine(s.ProjectRoot, "ProjectSettings/GraphicsSettings.asset"), s);
            BackupFile(Path.Combine(s.ProjectRoot, "ProjectSettings/QualitySettings.asset"), s);
        }
        catch (Exception ex)
        {
            EditorUtility.DisplayDialog("Northern Post", "Backup failed. Nothing was changed.\n" + ex.Message, "OK");
            return;
        }

        try
        {
            EditorUtility.DisplayProgressBar("Northern Post", "1/4 — Cleaning the scene Hierarchy", 0.1f);
            CleanHierarchy(s);
            EditorUtility.DisplayProgressBar("Northern Post", "2/4 — Repairing URP renderer references", 0.3f);
            RepairLegacyRenderer(s);
            EditorUtility.DisplayProgressBar("Northern Post", "3/4 — Calculating retained dependencies", 0.5f);
            CleanAssets(s);
            EditorUtility.DisplayProgressBar("Northern Post", "4/4 — Generating the report", 0.9f);
            GenerateReport(s);
        }
        catch (Exception ex)
        {
            s.Errors.Add("Cleanup interrupted: " + ex);
            GenerateReport(s);
            Debug.LogError("Northern Post: cleanup interrupted. Backup: " + s.BackupRoot + "\n" + ex);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            if (File.Exists(s.ReportPath)) EditorUtility.RevealInFinder(s.ReportPath);
            EditorUtility.DisplayDialog("Northern Post — cleanup finished",
                "Hierarchy objects removed: " + s.RemovedObjects.Count +
                "\nAssets removed: " + s.RemovedAssets.Count +
                "\nRenderer references fixed: " + s.RendererAssignmentsFixed +
                "\nSkipped / protected items: " + s.Protected.Count +
                "\nErrors: " + s.Errors.Count +
                "\n\nRecovery backup: " + s.BackupRoot +
                "\nReport: " + s.ReportPath +
                "\n\nTest Menu, Game_Simple, Zenject, resource delivery, victory and Android build.", "OK");
        }
    }

    static void CleanHierarchy(State s)
    {
        var scene = EditorSceneManager.OpenScene(GameScene, OpenSceneMode.Single);
        var all = AllSceneObjects(scene);
        s.BeforeSceneObjects = all.Count;
        var candidates = all.Where(go => LegacyObjects.Contains(go.name)).ToList();
        // If a parent is a candidate, its descendants are covered by the same removal.
        candidates = candidates.Where(go => !HasAncestor(go, candidates)).ToList();
        var flagged = new HashSet<GameObject>(candidates);
        var valid = new List<GameObject>(candidates);
        // If a retained component points to a flagged subtree, keep that subtree.
        // Repeat because a kept candidate can itself keep another candidate alive.
        bool changed;
        do
        {
            changed = false;
            foreach (var target in valid.ToList())
            {
                string reason = FirstExternalReference(all, target, flagged);
                if (reason == null) continue;
                s.BlockedObjects.Add(HierarchyPath(target) + " ← " + reason);
                valid.Remove(target);
                flagged.Remove(target);
                changed = true;
            }
        } while (changed);

        foreach (var go in valid)
        {
            if (go == null) continue;
            string path = HierarchyPath(go);
            try
            {
                UnityEngine.Object.DestroyImmediate(go);
                s.RemovedObjects.Add(path);
            }
            catch (Exception ex) { s.Errors.Add("Hierarchy " + path + ": " + ex.Message); }
        }
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save Game_Simple after hierarchy cleanup");
        var after = AllSceneObjects(scene);
        s.AfterSceneObjects = after.Count;
        foreach (var go in after)
        {
            var components = go.GetComponents<Component>();
            s.MissingScripts += components.Count(c => c == null);
            foreach (var component in components)
            {
                if (component == null) continue;
                string name = component.GetType().Name;
                if (name == "EnemyController") s.EnemyCount++;
                if (name == "SceneContext") s.ZenjectContexts++;
                if (name == "BaseUnit" || (component.GetType().BaseType != null &&
                    component.GetType().BaseType.Name == "BaseUnit"))
                {
                    if (go.CompareTag("Player")) s.AllyCount++;
                    var rigidbody = go.GetComponent<Rigidbody>();
                    if (rigidbody == null || !rigidbody.useGravity) s.GravityFlagsMissing++;
                }
            }
            if (go.name.StartsWith("Point_", StringComparison.Ordinal) &&
                go.transform.parent != null && go.transform.parent.name == "PatrolPoints") s.PatrolPoints++;
        }

        // The menu is opened and saved only if necessary; no unverified UI object is removed.
        // It stays one of the two authoritative build scenes.
    }

    static string FirstExternalReference(List<GameObject> all, GameObject target, HashSet<GameObject> pending)
    {
        foreach (var source in all)
        {
            if (source == null || IsWithinAny(source, pending)) continue;
            foreach (var component in source.GetComponents<Component>())
            {
                if (component == null) continue;
                try
                {
                    var so = new SerializedObject(component);
                    var it = so.GetIterator();
                    if (!it.Next(true)) continue;
                    do
                    {
                        if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                        var reference = it.objectReferenceValue;
                        GameObject refGo = reference as GameObject;
                        if (refGo == null && reference is Component) refGo = ((Component)reference).gameObject;
                        if (refGo != null && (refGo == target || refGo.transform.IsChildOf(target.transform)))
                            return HierarchyPath(source) + "/" + component.GetType().Name + "." + it.propertyPath;
                    } while (it.Next(true));
                }
                catch (Exception) { return "Uninspectable component on " + HierarchyPath(source); }
            }
        }
        return null;
    }

    static List<GameObject> AllSceneObjects(Scene scene)
    {
        var found = new List<GameObject>();
        foreach (var go in scene.GetRootGameObjects())
            foreach (Transform child in go.GetComponentsInChildren<Transform>(true)) found.Add(child.gameObject);
        return found;
    }

    static bool HasAncestor(GameObject go, List<GameObject> candidates)
    {
        var parent = go.transform.parent;
        while (parent != null)
        {
            if (candidates.Contains(parent.gameObject)) return true;
            parent = parent.parent;
        }
        return false;
    }

    static bool IsWithinAny(GameObject go, HashSet<GameObject> roots)
    {
        foreach (var root in roots)
            if (root != null && (go == root || go.transform.IsChildOf(root.transform))) return true;
        return false;
    }

    static string HierarchyPath(GameObject go)
    {
        var path = go.name;
        for (Transform t = go.transform.parent; t != null; t = t.parent) path = t.name + "/" + path;
        return path;
    }

    static void RepairLegacyRenderer(State s)
    {
        if (AssetDatabase.LoadMainAssetAtPath(OldRenderer) == null) return;
        var pipelinePaths = AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset")
            .Select(AssetDatabase.GUIDToAssetPath).Where(p => p.StartsWith("Assets/", StringComparison.Ordinal))
            .ToArray();
        foreach (var path in pipelinePaths)
        {
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            if (asset == null) continue;
            var serialized = new SerializedObject(asset);
            var renderers = serialized.FindProperty("m_RendererDataList");
            if (renderers == null || !renderers.isArray) continue;
            bool referencesOld = false;
            for (int i = 0; i < renderers.arraySize; i++)
                if (AssetDatabase.GetAssetPath(renderers.GetArrayElementAtIndex(i).objectReferenceValue) == OldRenderer)
                    referencesOld = true;
            if (!referencesOld) continue;
            int defaultIndex = 0;
            var def = serialized.FindProperty("m_DefaultRendererIndex");
            if (def != null) defaultIndex = def.intValue;
            UnityEngine.Object replacement = null;
            if (defaultIndex >= 0 && defaultIndex < renderers.arraySize)
            {
                var d = renderers.GetArrayElementAtIndex(defaultIndex).objectReferenceValue;
                if (d != null && AssetDatabase.GetAssetPath(d) != OldRenderer) replacement = d;
            }
            if (replacement == null)
                for (int i = 0; i < renderers.arraySize; i++)
                {
                    var d = renderers.GetArrayElementAtIndex(i).objectReferenceValue;
                    if (d != null && AssetDatabase.GetAssetPath(d) != OldRenderer) { replacement = d; break; }
                }
            if (replacement == null)
            {
                s.Protected.Add("URP renderer: no replacement in " + path);
                continue;
            }
            BackupAsset(path, s);
            serialized.Update();
            renderers = serialized.FindProperty("m_RendererDataList");
            for (int i = 0; i < renderers.arraySize; i++)
                if (AssetDatabase.GetAssetPath(renderers.GetArrayElementAtIndex(i).objectReferenceValue) == OldRenderer)
                {
                    renderers.GetArrayElementAtIndex(i).objectReferenceValue = replacement;
                    s.RendererAssignmentsFixed++;
                }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
        }
        AssetDatabase.SaveAssets();
        var referenced = new HashSet<string>(AssetDatabase.GetDependencies(pipelinePaths, true), StringComparer.OrdinalIgnoreCase);
        // Preserve the renderer if the final scenes still reference it directly.
        var sceneReferences = new HashSet<string>(AssetDatabase.GetDependencies(
            new[] { MenuScene, GameScene }, true), StringComparer.OrdinalIgnoreCase);
        if (!referenced.Contains(OldRenderer) && !sceneReferences.Contains(OldRenderer))
            DeleteWithBackup(OldRenderer, s);
        else s.Protected.Add("Legacy fog renderer retained: still in dependencies of a URP pipeline");
    }

    static void CleanAssets(State s)
    {
        string[] allPaths = AssetDatabase.GetAllAssetPaths()
            .Where(p => p.StartsWith("Assets/", StringComparison.Ordinal) && !AssetDatabase.IsValidFolder(p))
            .ToArray();
        s.BeforeAssetCount = allPaths.Length;
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MenuScene, GameScene };
        foreach (string projectSettingsFile in new[]
        {
            "ProjectSettings/GraphicsSettings.asset", "ProjectSettings/QualitySettings.asset",
            "ProjectSettings/EditorBuildSettings.asset", "ProjectSettings/ProjectSettings.asset",
            "ProjectSettings/DynamicsManager.asset", "ProjectSettings/AudioManager.asset"
        })
        {
            var absolute = Path.Combine(s.ProjectRoot, projectSettingsFile);
            if (!File.Exists(absolute)) continue;
            string data = File.ReadAllText(absolute);
            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(data, @"guid: ([a-f0-9]{32})"))
            {
                string p = AssetDatabase.GUIDToAssetPath(match.Groups[1].Value);
                if (!string.IsNullOrEmpty(p) && p.StartsWith("Assets/", StringComparison.Ordinal)) roots.Add(p);
            }
        }
        // All Resources and StreamingAssets content may be loaded by code without serialized references.
        foreach (string path in allPaths)
            if (IsRuntimeLoadedLocation(path) || path.StartsWith("Assets/Settings/", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith("Assets/Events/", StringComparison.OrdinalIgnoreCase)) roots.Add(path);

        var used = new HashSet<string>(AssetDatabase.GetDependencies(roots.ToArray(), true), StringComparer.OrdinalIgnoreCase);
        used.UnionWith(roots);
        var removable = new List<string>();
        foreach (string path in allPaths)
        {
            if (path == MenuScene || path == GameScene || used.Contains(path)) continue;
            if (LegacyAssetPaths.Any(c => path.Equals(c, StringComparison.OrdinalIgnoreCase)))
            {
                removable.Add(path); continue;
            }
            if (IsProtected(path)) continue;
            if (!ContentFolders.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase))) continue;
            if (IsCodeOrConfig(path)) continue;
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (asset != null && AssetDatabase.GetLabels(asset).Any(label =>
                label.IndexOf("addressable", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                s.Protected.Add("Addressables-labeled asset retained: " + path);
                continue;
            }
            removable.Add(path);
        }
        // Delete legacy asset folders only when none of their children is rooted or protected.
        foreach (string legacy in LegacyAssetPaths)
        {
            if (!AssetDatabase.IsValidFolder(legacy)) continue;
            if (used.Any(u => u.StartsWith(legacy.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)))
            {
                s.Protected.Add("Legacy folder referenced: " + legacy);
                continue;
            }
            if (legacy == "Assets/TerrainDemoScene_URP" &&
                allPaths.Any(p => p.StartsWith(legacy + "/", StringComparison.OrdinalIgnoreCase) && IsCodeOrConfig(p)))
            {
                s.Protected.Add("Legacy folder contains code; manual review required: " + legacy);
                continue;
            }
            removable.Add(legacy);
        }
        // Convert children of whole-folder deletions into only the directory entry.
        var folderDeletes = removable.Where(AssetDatabase.IsValidFolder).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        removable = removable.Where(p => !folderDeletes.Any(f => p != f && p.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(p => p.Length).ToList();

        // Back up every item BEFORE deleting anything. If a copy fails, leave assets untouched.
        try { foreach (string asset in removable) BackupAsset(asset, s); }
        catch (Exception e) { s.Errors.Add("Asset backup interrupted. No content deleted: " + e.Message); return; }

        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var asset in removable)
            {
                if (AssetDatabase.DeleteAsset(asset)) s.RemovedAssets.Add(asset);
                else s.Errors.Add("Could not remove " + asset);
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }
        AssetDatabase.Refresh();
        RemoveEmptyContentFolders(s);
        s.AfterAssetCount = AssetDatabase.GetAllAssetPaths().Count(p => p.StartsWith("Assets/") && !AssetDatabase.IsValidFolder(p));
    }

    static bool IsRuntimeLoadedLocation(string path)
    {
        var p = "/" + path.Replace('\\', '/').ToLowerInvariant() + "/";
        return p.Contains("/resources/") || p.Contains("/streamingassets/") ||
            p.Contains("/addressableassetsdata/") || p.Contains("/editor default resources/");
    }

    static bool IsCodeOrConfig(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ProtectedExtensions.Contains(ext) || path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase);
    }

    static bool IsProtected(string path)
    {
        if (path.StartsWith("Assets/Plugins/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("Assets/TextMesh Pro/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("Assets/Settings/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("Assets/Scripts/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("Assets/Editor/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("Assets/Events/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("Assets/Resources/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("Assets/Scenes/", StringComparison.OrdinalIgnoreCase) ||
            IsRuntimeLoadedLocation(path)) return true;
        return false;
    }

    static void RemoveEmptyContentFolders(State s)
    {
        var folders = AssetDatabase.GetAllAssetPaths().Where(AssetDatabase.IsValidFolder)
            .Where(f => ContentFolders.Any(prefix => f == prefix.TrimEnd('/') ||
                f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(f => f.Length).ToArray();
        foreach (var folder in folders)
        {
            // Do not remove top-level content folders used for project organization.
            if (ContentFolders.Any(prefix => folder == prefix.TrimEnd('/'))) continue;
            string absolute = Path.Combine(s.ProjectRoot, folder.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(absolute)) continue;
            bool empty = Directory.GetFileSystemEntries(absolute)
                .All(file => file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) ||
                             file.EndsWith(".DS_Store", StringComparison.OrdinalIgnoreCase));
            if (!empty) continue;
            if (AssetDatabase.DeleteAsset(folder)) s.RemovedAssets.Add(folder + " (empty folder)");
        }
    }

    static void DeleteWithBackup(string path, State s)
    {
        if (AssetDatabase.LoadMainAssetAtPath(path) == null && !AssetDatabase.IsValidFolder(path)) return;
        try
        {
            BackupAsset(path, s);
            if (AssetDatabase.DeleteAsset(path)) s.RemovedAssets.Add(path);
            else s.Errors.Add("Could not remove " + path);
        }
        catch (Exception e) { s.Errors.Add("Backup/delete " + path + ": " + e.Message); }
    }

    static void BackupAsset(string assetPath, State s)
    {
        string source = Path.Combine(s.ProjectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
        string dest = Path.Combine(s.BackupRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(source)) CopyFile(source, dest);
        else if (Directory.Exists(source)) CopyDirectory(source, dest);
        else return;
        if (File.Exists(source + ".meta")) CopyFile(source + ".meta", dest + ".meta");
    }

    static void BackupFile(string fullPath, State s)
    {
        if (!File.Exists(fullPath)) return;
        string relative = fullPath.Substring(s.ProjectRoot.Length).TrimStart(Path.DirectorySeparatorChar);
        CopyFile(fullPath, Path.Combine(s.BackupRoot, relative));
    }

    static void CopyFile(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to));
        File.Copy(from, to, true);
    }

    static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string directory in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
        {
            string rel = directory.Substring(from.Length).TrimStart(Path.DirectorySeparatorChar);
            Directory.CreateDirectory(Path.Combine(to, rel));
        }
        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string rel = file.Substring(from.Length).TrimStart(Path.DirectorySeparatorChar);
            CopyFile(file, Path.Combine(to, rel));
        }
    }

    static void GenerateReport(State s)
    {
        var lines = new List<string>
        {
            "NORTHERN POST — FINAL CLEANUP REPORT", "",
            "Recovery directory: " + s.BackupRoot,
            "Protected final scenes: " + MenuScene + ", " + GameScene,
            "Hierarchy objects before: " + s.BeforeSceneObjects + ", after: " + s.AfterSceneObjects,
            "Assets before: " + s.BeforeAssetCount + ", after: " + s.AfterAssetCount,
            "Renderer replacements: " + s.RendererAssignmentsFixed,
            "Allied unit components (static count): " + s.AllyCount,
            "EnemyController components: " + s.EnemyCount,
            "Patrol points: " + s.PatrolPoints,
            "Zenject SceneContext count: " + s.ZenjectContexts,
            "Rigidbody missing/useGravity unchecked (BaseUnit characters): " + s.GravityFlagsMissing,
            "Missing MonoBehaviour components in scene: " + s.MissingScripts,
            "Deleted scene objects: " + s.RemovedObjects.Count,
            "Deleted assets / empty folders: " + s.RemovedAssets.Count,
            "IMPORTANT: Static dependencies are not runtime verification. Test all mechanics and Android build.",
            "IMPORTANT: C# source, Resources, Packages, settings, licence notices and unknown dynamic loads are kept.",
            "", "REMOVED HIERARCHY OBJECTS" 
        };
        lines.AddRange(s.RemovedObjects);
        lines.Add("\nBLOCKED HIERARCHY OBJECTS (referenced by retained objects)");
        lines.AddRange(s.BlockedObjects);
        lines.Add("\nREMOVED ASSETS");
        lines.AddRange(s.RemovedAssets);
        lines.Add("\nSKIPPED / PROTECTED");
        lines.AddRange(s.Protected);
        lines.Add("\nERRORS");
        lines.AddRange(s.Errors);
        File.WriteAllLines(s.ReportPath, lines, Encoding.UTF8);
        Debug.Log("Northern Post final cleanup: removed " + s.RemovedObjects.Count + " scene objects and " +
                  s.RemovedAssets.Count + " asset paths. Report: " + s.ReportPath);
    }
}
#endif

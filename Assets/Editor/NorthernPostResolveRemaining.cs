#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

public static class NorthernPostResolveRemaining
{
    const string GameScene = "Assets/Scenes/Game_Simple.unity";
    const string MenuScene = "Assets/Scenes/Menu.unity";
    const string OldTerrain = "Assets/TerrainDemoScene_URP";
    const string NewTerrain = "Assets/NorthernPost/Environment";
    const string OldCameraPath = "Player/Main Camera/FogOfWarCamera";
    const string MainCameraPath = "Player/Main Camera";

    sealed class Results
    {
        public string Project, Backup, Report;
        public int CameraStackLinks, CamerasRemoved, TerrainBefore, TerrainRequired, TerrainMoved, TerrainRemoved, Kinematic;
        public readonly List<string> Notes = new List<string>();
        public readonly List<string> Problems = new List<string>();
        public readonly List<string> Moves = new List<string>();
    }

    [MenuItem("Tools/Northern Post/FINAL - Resolve remaining minimap and terrain")]
    public static void Execute()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling)
        {
            EditorUtility.DisplayDialog("Northern Post", "Останови Play и дождись компиляции.", "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GameScene) == null ||
            AssetDatabase.LoadAssetAtPath<SceneAsset>(MenuScene) == null)
        {
            EditorUtility.DisplayDialog("Northern Post", "Сцены Menu или Game_Simple не найдены. Ничего не изменено.", "OK");
            return;
        }
        if (!EditorUtility.DisplayDialog("Northern Post — final dependencies",
            "Команда удалит старую FogOfWarCamera из URP Camera Stack, затем перенесёт используемые ресурсы Terrain с сохранением GUID и удалит ненужные остатки.\n\n" +
            "Перед изменениями будет сохранена резервная копия сцены и всей папки Terrain вне проекта.\n\n" +
            "Если обнаружатся зависимые от пути файлы или ошибки переноса, опасное удаление будет пропущено. Rigidbody и игровые скрипты не изменяются.",
            "Сделать копию и выполнить", "Отмена")) return;

        var r = new Results();
        r.Project = Path.GetDirectoryName(Application.dataPath);
        r.Report = Path.Combine(r.Project, "NorthernPost_LastCleanup_Report.txt");
        var parent = Directory.GetParent(r.Project);
        if (parent == null) return;
        r.Backup = Path.Combine(parent.FullName, "NorthernPost_LastCleanupBackup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        try
        {
            Directory.CreateDirectory(r.Backup);
            BackupFile(GameScene, r);
            BackupFile(MenuScene, r);
            if (AssetDatabase.IsValidFolder(OldTerrain)) BackupFolder(OldTerrain, r);
        }
        catch (Exception ex)
        {
            EditorUtility.DisplayDialog("Northern Post", "Резервная копия не создана. Изменений нет:\n" + ex.Message, "OK");
            return;
        }

        try
        {
            EditorUtility.DisplayProgressBar("Northern Post", "Removing obsolete overlay camera", 0.1f);
            RemoveOldCamera(r);
            EditorUtility.DisplayProgressBar("Northern Post", "Migrating referenced terrain assets", 0.4f);
            MigrateTerrain(r);
            EditorUtility.DisplayProgressBar("Northern Post", "Saving and validating", 0.9f);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            var scene = SceneManager.GetActiveScene();
            if (scene.IsValid())
                foreach (var go in GetSceneObjects(scene))
                    if (go.GetComponent<Rigidbody>() != null && go.GetComponent<Rigidbody>().isKinematic)
                        r.Kinematic++;
        }
        catch (Exception ex)
        {
            r.Problems.Add("Interrupted: " + ex);
            Debug.LogError("Northern Post: " + ex);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            WriteReport(r);
            EditorUtility.RevealInFinder(r.Report);
            EditorUtility.DisplayDialog("Northern Post — finished",
                "Minimap camera removed: " + r.CamerasRemoved +
                "\nCamera Stack links removed: " + r.CameraStackLinks +
                "\nTerrain assets moved: " + r.TerrainMoved +
                "\nOld Terrain folder deleted: " + (r.TerrainRemoved == 1 ? "Yes" : "No") +
                "\nWarnings / protected: " + r.Notes.Count +
                "\nErrors: " + r.Problems.Count +
                "\n\nReport: " + r.Report +
                "\nBackup: " + r.Backup +
                "\n\nTest Game_Simple and Menu in Play mode.", "OK");
        }
    }

    static void RemoveOldCamera(Results r)
    {
        var scene = EditorSceneManager.OpenScene(GameScene, OpenSceneMode.Single);
        var all = GetSceneObjects(scene);
        var old = all.FirstOrDefault(x => ScenePath(x) == OldCameraPath);
        if (old == null) { r.Notes.Add("FogOfWarCamera already absent"); return; }
        var main = all.FirstOrDefault(x => ScenePath(x) == MainCameraPath);
        if (main == null)
        {
            r.Notes.Add("Main Camera missing; legacy overlay camera left untouched");
            return;
        }
        var data = main.GetComponent<UniversalAdditionalCameraData>();
        var camera = old.GetComponent<Camera>();
        if (data == null || camera == null)
        {
            r.Notes.Add("Missing Camera or UniversalAdditionalCameraData; legacy overlay kept");
            return;
        }

        // The previous cleanup was blocked by the URP overlay camera list.
        for (int i = data.cameraStack.Count - 1; i >= 0; i--)
        {
            if (data.cameraStack[i] != camera) continue;
            data.cameraStack.RemoveAt(i);
            r.CameraStackLinks++;
        }
        EditorUtility.SetDirty(data);
        EditorSceneManager.MarkSceneDirty(scene);

        string other = FindExternalReference(GetSceneObjects(scene), old);
        if (other != null)
        {
            r.Notes.Add("FogOfWarCamera retained; still referenced from " + other);
        }
        else
        {
            UnityEngine.Object.DestroyImmediate(old);
            r.CamerasRemoved++;
        }
        if (!EditorSceneManager.SaveScene(scene))
            throw new IOException("Could not save Game_Simple. Restore it from the backup.");
    }

    static string FindExternalReference(List<GameObject> all, GameObject target)
    {
        foreach (var source in all)
        {
            if (source == null || source == target || source.transform.IsChildOf(target.transform)) continue;
            foreach (var comp in source.GetComponents<Component>())
            {
                // Transform child and parent links are not functional camera dependencies.
                if (comp == null || comp is Transform) continue;
                try
                {
                    var so = new SerializedObject(comp);
                    var p = so.GetIterator();
                    if (!p.Next(true)) continue;
                    do
                    {
                        if (p.propertyType != SerializedPropertyType.ObjectReference) continue;
                        var value = p.objectReferenceValue;
                        GameObject refGo = value as GameObject;
                        if (refGo == null && value is Component) refGo = ((Component)value).gameObject;
                        if (refGo != null && (refGo == target || refGo.transform.IsChildOf(target.transform)))
                            return ScenePath(source) + "/" + comp.GetType().Name + "." + p.propertyPath;
                    } while (p.Next(true));
                }
                catch (Exception ex)
                {
                    return "unreadable component at " + ScenePath(source) + " (" + ex.GetType().Name + ")";
                }
            }
        }
        return null;
    }

    static void MigrateTerrain(Results r)
    {
        if (!AssetDatabase.IsValidFolder(OldTerrain))
        {
            r.Notes.Add("Legacy Terrain folder already absent");
            return;
        }
        string[] oldAssets = TerrainAssets();
        r.TerrainBefore = oldAssets.Length;
        var roots = GetReferenceRoots(r);
        var deps = new HashSet<string>(AssetDatabase.GetDependencies(roots.ToArray(), true), StringComparer.OrdinalIgnoreCase);
        deps.UnionWith(roots);
        var required = new HashSet<string>(oldAssets.Where(deps.Contains), StringComparer.OrdinalIgnoreCase);

        // Shader Graph custom-function paths are sometimes textual paths instead of GUID references.
        // Follow such paths, and keep HLSL includes with active shader graphs.
        ExpandTextDependencies(oldAssets, required, r);
        r.TerrainRequired = required.Count;

        // Exclude one-off Editor cleanup tools from this test: those scripts necessarily
        // name the old folder and created the previous false positive.
        var runtimeSources = AssetDatabase.GetAllAssetPaths()
            .Where(p => p.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) &&
                        p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) &&
                        !p.Contains("/Editor/") && !p.StartsWith(OldTerrain + "/", StringComparison.OrdinalIgnoreCase));
        foreach (string source in runtimeSources)
        {
            if (!TextFileContains(source, "TerrainDemoScene_URP", r)) continue;
            r.Notes.Add("Stopped: gameplay code contains a literal legacy terrain path: " + source);
            return;
        }

        // A live Shader Graph can include an external file by path. We relocate it and
        // rewrite the path in text assets after all moves have completed.
        foreach (string path in oldAssets)
        {
            if (IsNotice(path)) required.Add(path);
            if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".asmref", StringComparison.OrdinalIgnoreCase) ||
                path.Contains("/Resources/") || path.Contains("/StreamingAssets/"))
            {
                // Never delete path/assembly-sensitive assets on an automated pass.
                required.Add(path);
            }
        }
        r.TerrainRequired = required.Count;
        // The destination directory tree must be fully registered in Unity's AssetDatabase
        // BEFORE asset moves begin. Creating folders inside StartAssetEditing delays their
        // registration and makes every ValidateMoveAsset report "Parent directory is not in asset database".
        var ordered = required.OrderBy(p => p, StringComparer.Ordinal).ToArray();
        EnsureFolder(NewTerrain);
        var targetFolders = ordered
            .Select(p => Path.GetDirectoryName(NewTerrain + p.Substring(OldTerrain.Length)).Replace('\\', '/'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p.Count(c => c == '/'))
            .ThenBy(p => p, StringComparer.Ordinal)
            .ToArray();
        foreach (var folder in targetFolders) EnsureFolder(folder);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach (var folder in targetFolders)
        {
            if (AssetDatabase.IsValidFolder(folder)) continue;
            r.Problems.Add("Destination directory not registered in Unity: " + folder);
            r.Notes.Add("No terrain resources moved because a destination folder is missing");
            return;
        }

        bool failed = false;
        var expectedGuids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Only ~30 referenced assets need relocating: avoid StartAssetEditing here,
        // because each move must see the newly registered destination folders.
        foreach (string path in ordered)
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (string.IsNullOrEmpty(guid))
            {
                failed = true;
                r.Problems.Add("Source GUID not found: " + path);
                continue;
            }
            string target = NewTerrain + path.Substring(OldTerrain.Length);
            string validation = AssetDatabase.ValidateMoveAsset(path, target);
            if (!string.IsNullOrEmpty(validation))
            {
                failed = true;
                r.Problems.Add("ValidateMoveAsset: " + path + " -> " + validation);
                continue;
            }
            string err = AssetDatabase.MoveAsset(path, target);
            if (!string.IsNullOrEmpty(err))
            {
                failed = true;
                r.Problems.Add("MoveAsset: " + path + " -> " + target + ": " + err);
            }
            else
            {
                expectedGuids[target] = guid;
                r.TerrainMoved++;
                r.Moves.Add(path + " => " + target);
            }
        }
        AssetDatabase.Refresh();
        foreach (var pair in expectedGuids)
        {
            if (AssetDatabase.AssetPathToGUID(pair.Key) == pair.Value) continue;
            failed = true;
            r.Problems.Add("GUID mismatch: " + pair.Key + " (expected " + pair.Value + ")");
        }

        // Preserve old GUIDs and replace only literal source path references in text
        // Shader Graph / shader / HLSL assets. Never rewrite binary models or textures.
        foreach (string move in r.Moves)
        {
            string newPath = move.Substring(move.IndexOf(" => ", StringComparison.Ordinal) + 4);
            if (!IsTextShader(newPath)) continue;
            string abs = Path.Combine(r.Project, newPath);
            try
            {
                string txt = File.ReadAllText(abs);
                string modified = txt.Replace(OldTerrain + "/", NewTerrain + "/");
                if (modified == txt) continue;
                File.WriteAllText(abs, modified, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(newPath, ImportAssetOptions.ForceUpdate);
                r.Notes.Add("Updated embedded shader path: " + newPath);
            }
            catch (Exception ex)
            {
                failed = true;
                r.Problems.Add("Could not update shader path " + newPath + ": " + ex.Message);
            }
        }
        AssetDatabase.Refresh();
        if (failed)
        {
            r.Notes.Add("Old Terrain folder preserved because one or more migration steps failed");
            return;
        }

        var activeAfter = new HashSet<string>(AssetDatabase.GetDependencies(GetReferenceRoots(r).ToArray(), true), StringComparer.OrdinalIgnoreCase);
        var remaining = TerrainAssets();
        var remainingDeps = remaining.Where(activeAfter.Contains).ToArray();
        var sensitive = remaining.Where(p => IsNotice(p) || p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".asmdef", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".asmref", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("/Resources/") || p.Contains("/StreamingAssets/")).ToArray();
        if (remainingDeps.Length > 0 || sensitive.Length > 0)
        {
            foreach (var p in remainingDeps.Take(30)) r.Notes.Add("Retained referenced asset: " + p);
            foreach (var p in sensitive.Take(30)) r.Notes.Add("Retained path-sensitive asset: " + p);
            r.Notes.Add("Old Terrain folder not deleted; " + remaining.Length + " files remain, some protected");
            return;
        }
        if (AssetDatabase.DeleteAsset(OldTerrain)) r.TerrainRemoved = 1;
        else r.Problems.Add("Unity refused to delete unused Terrain folder");
    }

    static void ExpandTextDependencies(string[] oldAssets, HashSet<string> required, Results r)
    {
        var shaderPaths = required.Where(IsTextShader).ToList();
        if (shaderPaths.Count > 0)
            foreach (var path in oldAssets)
                if (path.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".cginc", StringComparison.OrdinalIgnoreCase))
                    required.Add(path);
        var candidates = oldAssets.Where(p => !required.Contains(p)).ToArray();
        foreach (string shader in shaderPaths)
        {
            string file = Path.Combine(r.Project, shader);
            if (!File.Exists(file)) continue;
            try
            {
                string txt = File.ReadAllText(file);
                foreach (string path in candidates)
                    if (txt.IndexOf(path, StringComparison.OrdinalIgnoreCase) >= 0) required.Add(path);
            }
            catch (Exception e) { r.Notes.Add("Shader reference inspection failed: " + shader + " " + e.Message); }
        }
    }

    static bool IsTextShader(string p)
    {
        return p.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".shadersubgraph", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".hlsl", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".cginc", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) ||
            p.EndsWith(".compute", StringComparison.OrdinalIgnoreCase);
    }
    static bool IsNotice(string p)
    {
        string file = Path.GetFileName(p);
        return file.IndexOf("license", StringComparison.OrdinalIgnoreCase) >= 0 ||
            file.IndexOf("notice", StringComparison.OrdinalIgnoreCase) >= 0 ||
            file.IndexOf("copyright", StringComparison.OrdinalIgnoreCase) >= 0;
    }
    static bool TextFileContains(string path, string value, Results r)
    {
        try { return File.ReadAllText(Path.Combine(r.Project, path)).IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0; }
        catch (Exception e)
        {
            r.Notes.Add("Stopped: cannot inspect source code " + path + ": " + e.Message);
            return true;
        }
    }
    static string[] TerrainAssets()
    {
        return AssetDatabase.GetAllAssetPaths()
            .Where(p => p.StartsWith(OldTerrain + "/", StringComparison.OrdinalIgnoreCase) &&
                        !AssetDatabase.IsValidFolder(p)).ToArray();
    }
    static HashSet<string> GetReferenceRoots(Results r)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { GameScene, MenuScene };
        foreach (string p in AssetDatabase.GetAllAssetPaths())
        {
            if (p.StartsWith("Assets/Resources/", StringComparison.OrdinalIgnoreCase) ||
                p.StartsWith("Assets/StreamingAssets/", StringComparison.OrdinalIgnoreCase) ||
                p.StartsWith("Assets/Events/", StringComparison.OrdinalIgnoreCase) ||
                p.StartsWith("Assets/AddressableAssetsData/", StringComparison.OrdinalIgnoreCase)) roots.Add(p);
        }
        foreach (string file in new[]
        {
            "ProjectSettings/GraphicsSettings.asset", "ProjectSettings/QualitySettings.asset",
            "ProjectSettings/EditorBuildSettings.asset", "ProjectSettings/ProjectSettings.asset"
        })
        {
            string full = Path.Combine(r.Project, file);
            if (!File.Exists(full)) continue;
            foreach (Match m in Regex.Matches(File.ReadAllText(full), @"guid:\s*([a-fA-F0-9]{32})"))
            {
                string asset = AssetDatabase.GUIDToAssetPath(m.Groups[1].Value);
                if (!string.IsNullOrEmpty(asset) && asset.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) roots.Add(asset);
            }
        }
        return roots;
    }
    static List<GameObject> GetSceneObjects(Scene scene)
    {
        var result = new List<GameObject>();
        foreach (var root in scene.GetRootGameObjects())
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true)) result.Add(child.gameObject);
        return result;
    }
    static string ScenePath(GameObject go)
    {
        string result = go.name;
        for (Transform p = go.transform.parent; p != null; p = p.parent) result = p.name + "/" + result;
        return result;
    }
    static void EnsureFolder(string path)
    {
        string root = "Assets";
        foreach (string part in path.Replace('\\', '/').Split('/').Skip(1))
        {
            if (part.Length == 0) continue;
            string next = root + "/" + part;
            if (!AssetDatabase.IsValidFolder(next))
            {
                string folderGuid = AssetDatabase.CreateFolder(root, part);
                if (string.IsNullOrEmpty(folderGuid) && !AssetDatabase.IsValidFolder(next))
                    throw new IOException("Cannot create Unity asset directory: " + next);
            }
            root = next;
        }
    }
    static void BackupFile(string relative, Results r)
    {
        string source = Path.Combine(r.Project, relative);
        if (!File.Exists(source)) return;
        string target = Path.Combine(r.Backup, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        File.Copy(source, target, true);
        if (File.Exists(source + ".meta")) File.Copy(source + ".meta", target + ".meta", true);
    }
    static void BackupFolder(string relative, Results r)
    {
        string src = Path.Combine(r.Project, relative);
        string dest = Path.Combine(r.Backup, relative);
        Directory.CreateDirectory(dest);
        foreach (string file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(dest, file.Substring(src.Length).TrimStart(Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(file, target, true);
        }
        if (File.Exists(src + ".meta")) File.Copy(src + ".meta", dest + ".meta", true);
    }
    static void WriteReport(Results r)
    {
        var data = new List<string>
        {
            "NORTHERN POST — REMAINING DEPENDENCIES", "",
            "Backup: " + r.Backup,
            "FogOfWarCamera removed: " + r.CamerasRemoved,
            "URP camera stack links removed: " + r.CameraStackLinks,
            "Terrain assets before: " + r.TerrainBefore,
            "Required assets (including notices/path-sensitive): " + r.TerrainRequired,
            "Terrain assets moved with original GUID: " + r.TerrainMoved,
            "Old Terrain folder removed: " + (r.TerrainRemoved == 1),
            "Kinematic Rigidbodies present (gravity not physical): " + r.Kinematic,
            "", "MOVED ASSETS"
        };
        data.AddRange(r.Moves);
        data.Add("\nPROTECTED / NOTES"); data.AddRange(r.Notes);
        data.Add("\nERRORS"); data.AddRange(r.Problems);
        File.WriteAllLines(r.Report, data, Encoding.UTF8);
        Debug.Log("Northern Post final terrain result: " + r.Report);
    }
}
#endif

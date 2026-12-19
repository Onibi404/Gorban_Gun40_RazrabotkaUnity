using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine;

public static class NorthernPostFinalBuildingCleanup
{
    const string BuildingPrefix = "Assets/Buildings/";
    static readonly StringComparer C = StringComparer.OrdinalIgnoreCase;
    static readonly HashSet<string> Types = new HashSet<string>(
        ".fbx .obj .blend .mesh .png .jpg .jpeg .tif .tiff .tga .psd .exr .dds .bmp .hdr .webp .mat .prefab .asset .anim .controller .overridecontroller .wav .mp3 .ogg".Split(' '), C);
    static readonly HashSet<string> TextTypes = new HashSet<string>(
        ".unity .prefab .asset .mat .meta .controller .anim .json .xml .txt .yaml .yml .cs .asmdef .asmref .shadergraph .shadersubgraph .shader .compute .hlsl .uxml .uss .playable .overridecontroller .preset .inputactions".Split(' '), C);
    static readonly Regex GuidRegex = new Regex(@"\b[0-9a-fA-F]{32}\b");
    static bool IsBuilding(string p) => p.StartsWith(BuildingPrefix, StringComparison.OrdinalIgnoreCase);
    static bool IsRoot(string p)
    {
        string s = "/" + p;
        return !Types.Contains(Path.GetExtension(p)) ||
            s.IndexOf("/Resources/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            s.IndexOf("/StreamingAssets/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            s.IndexOf("/AddressableAssetsData/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            s.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            s.IndexOf("/Plugins/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            s.IndexOf("/Settings/", StringComparison.OrdinalIgnoreCase) >= 0 ||
            s.IndexOf("/Gizmos/", StringComparison.OrdinalIgnoreCase) >= 0;
    }
    static string Full(string root, string p) => Path.Combine(root, p.Replace('/', Path.DirectorySeparatorChar));
    static string MiB(long n) => (n / 1048576d).ToString("F1") + " MiB";

    [MenuItem("Tools/Northern Post/FINAL - Remove unused construction system and assets")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
            EditorApplication.isUpdating) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if(!EditorUtility.DisplayDialog("Northern Post",
            "Remove legacy construction commands from the command post and barracks (building new structures will no longer be available). Existing buildings, recruitment, repair and resource delivery are retained. Original scene/prefabs and removed assets will be backed up. Continue?",
            "Remove legacy construction","Cancel")) return;
        AssetDatabase.SaveAssets();
        string root = Directory.GetParent(Application.dataPath).FullName;
        string backup = Path.Combine(Directory.GetParent(root).FullName,
            Path.GetFileName(root) + "_FinalBuildingBackup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
        string report = Path.Combine(backup, "BuildingDependencyChains.txt");
        var moved = new List<KeyValuePair<string,string>>();
        var edited = new List<string>();
        var patchLog = new List<string>();
        try
        {
            Directory.CreateDirectory(backup);
            PatchConstruction(root, backup, edited, patchLog);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            string[] paths = AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith("Assets/") &&
                !AssetDatabase.IsValidFolder(p) && File.Exists(Full(root,p))).Distinct(C).ToArray();
            if (!paths.Any(p => C.Equals(p,"Assets/Scenes/Game_Simple.unity")) ||
                !paths.Any(p => C.Equals(p,"Assets/Scenes/Menu.unity")))
                throw new Exception("Both working scenes must exist.");
            var all = new HashSet<string>(paths,C);
            var anchors = new HashSet<string>(paths.Where(p => IsRoot(p) || !File.Exists(Full(root,p)+".meta")),C);
            var graph = paths.ToDictionary(p=>p,p=>new HashSet<string>(C),C);
            var reasons = new Dictionary<string,string>(C);
            var guid = new Dictionary<string,string>(C);
            var folderGuids = new Dictionary<string,string>(C);
            foreach (string p in AssetDatabase.GetAllAssetPaths().Where(p=>p.StartsWith("Assets/")))
            {
                string g = AssetDatabase.AssetPathToGUID(p);
                if (string.IsNullOrEmpty(g)) continue;
                if (all.Contains(p)) guid[g]=p;
                else if (AssetDatabase.IsValidFolder(p)) folderGuids[g]=p;
            }
            var warnings = new List<string>();
            for (int i=0;i<paths.Length;i++)
            {
                string p=paths[i];
                if (i%50==0) EditorUtility.DisplayProgressBar("Northern Post","Checking direct references: "+p,0.5f*i/paths.Length);
                var importer=AssetImporter.GetAtPath(p);
                if (importer!=null && !string.IsNullOrEmpty(importer.assetBundleName))
                { anchors.Add(p); reasons[p]="AssetBundle"; }
                foreach (string d in AssetDatabase.GetDependencies(p,false))
                    if (all.Contains(d) && !C.Equals(d,p)) graph[p].Add(d);
            }
            foreach (string folder in new[]{"Assets","Packages","ProjectSettings"})
            {
                string baseDir=Full(root,folder);
                if (!Directory.Exists(baseDir)) continue;
                foreach(string file in Directory.EnumerateFiles(baseDir,"*",SearchOption.AllDirectories))
                {
                    if(!TextTypes.Contains(Path.GetExtension(file))) continue;
                    string path=file.Substring(root.Length+1).Replace('\\','/');
                    string owner=path.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)?path.Substring(0,path.Length-5):path;
                    if(path.EndsWith("/NorthernPostFinalBuildingCleanup.cs",StringComparison.OrdinalIgnoreCase) ||
                       path.EndsWith("/NorthernPostDependencyCleanup.cs",StringComparison.OrdinalIgnoreCase) ||
                       path.EndsWith("/NorthernPostBuildingsCleanup.cs",StringComparison.OrdinalIgnoreCase)) continue;
                    if(new FileInfo(file).Length>64L*1024*1024)
                    {
                        warnings.Add("Unscanned large serialized file: "+path);
                        continue;
                    }
                    string data=File.ReadAllText(file);
                    if (path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase) &&
                        path.IndexOf("/Editor/",StringComparison.OrdinalIgnoreCase)<0 &&
                        data.IndexOf("Assets/Buildings",StringComparison.OrdinalIgnoreCase)>=0)
                        warnings.Add("Runtime path reference: "+path);
                    foreach(Match m in GuidRegex.Matches(data))
                    {
                        string target, folderTarget;
                        if(guid.TryGetValue(m.Value,out target))
                        {
                            if(C.Equals(owner,target)) continue;
                            if(graph.ContainsKey(owner)) graph[owner].Add(target);
                            else { anchors.Add(target); reasons[target]=path; }
                        }
                        else if(folderGuids.TryGetValue(m.Value,out folderTarget) && !C.Equals(owner,folderTarget))
                        {
                            foreach(string child in paths.Where(p=>p.StartsWith(folderTarget+"/",StringComparison.OrdinalIgnoreCase)))
                            {
                                if(C.Equals(owner,child)) continue;
                                if(graph.ContainsKey(owner)) graph[owner].Add(child);
                                else {anchors.Add(child); reasons[child]=path+" (folder reference)";}
                            }
                        }
                    }
                }
            }

            // All scenes (not just the enabled pair), scripts, settings, dynamic folders and
            // bundle assets are protected. Other imported assets are only removable if
            // disconnected from these roots and no surviving asset can reference them.
            var parent=new Dictionary<string,string>(C);
            var queue=new Queue<string>();
            foreach(string p in anchors.OrderBy(p=>p.EndsWith(".unity",StringComparison.OrdinalIgnoreCase)?0:1).ThenBy(p=>p,C))
            { if(!parent.ContainsKey(p)){parent[p]=null;queue.Enqueue(p);} }
            while(queue.Count>0)
            {
                string p=queue.Dequeue();
                foreach(string d in graph[p]) if(!parent.ContainsKey(d)){parent[d]=p;queue.Enqueue(d);}
            }
            var building=paths.Where(p=>IsBuilding(p)&&Types.Contains(Path.GetExtension(p))).ToArray();
            var remove=new HashSet<string>(building.Where(p=>!parent.ContainsKey(p)),C);
            var reverse=paths.ToDictionary(p=>p,p=>new List<string>(),C);
            foreach(var pair in graph) foreach(string d in pair.Value) reverse[d].Add(pair.Key);
            // Quarantine only unreachable building assets plus other unreachable assets
            // pointing to them, so no asset that remains has a dangling reference.
            queue=new Queue<string>(remove);
            while(queue.Count>0)
            {
                string p=queue.Dequeue();
                foreach(string a in reverse[p])
                {
                    if(parent.ContainsKey(a))throw new Exception("Protected asset would lose a reference: "+a);
                    if(remove.Add(a))queue.Enqueue(a);
                }
            }
            if(remove.Any(p=>anchors.Contains(p)||!File.Exists(Full(root,p)+".meta")))
                throw new Exception("Proposed set contains a protected file.");
            foreach(var pair in graph)
                if(!remove.Contains(pair.Key)&&pair.Value.Any(remove.Contains))
                    throw new Exception("Remaining asset references proposed removal: "+pair.Key);
            long total=building.Sum(p=>new FileInfo(Full(root,p)).Length);
            long bytes=remove.Sum(p=>new FileInfo(Full(root,p)).Length);
            Directory.CreateDirectory(backup);
            var log=new StringBuilder();
            log.AppendLine("Northern Post — dependency chains");
            log.AppendLine("Project: "+root);
            log.AppendLine("Buildings: "+MiB(total));
            log.AppendLine("Proposed: "+remove.Count+" assets, "+MiB(bytes));
            log.AppendLine("Other-folder assets included: "+remove.Count(p=>!IsBuilding(p)));
            log.AppendLine("Protected roots: "+anchors.Count);
            log.AppendLine("Construction command changes:");
            foreach(string item in patchLog)log.AppendLine(item);
            log.AppendLine("Static analysis does not prove runtime safety. Test all gameplay.");
            foreach(string w in warnings)log.AppendLine("WARNING: "+w);
            log.AppendLine("\nSCENES");
            foreach(string s in paths.Where(p=>p.EndsWith(".unity",StringComparison.OrdinalIgnoreCase)))log.AppendLine(s);
            log.AppendLine("\nBUILDING GROUPS");
            foreach(var g in building.GroupBy(p=>p.Split('/')[2]).OrderBy(g=>g.Key,C))
                log.AppendLine(g.Key+": "+MiB(g.Sum(p=>new FileInfo(Full(root,p)).Length))+
                    "; proposed "+MiB(g.Where(remove.Contains).Sum(p=>new FileInfo(Full(root,p)).Length)));
            log.AppendLine("\nPROPOSED QUARANTINE");
            foreach(string p in remove.OrderBy(p=>p,C))log.AppendLine(p);
            log.AppendLine("\nPROTECTED BUILDING DEPENDENCY CHAINS (root -> asset)");
            foreach(string p in building.Where(parent.ContainsKey).OrderByDescending(p=>new FileInfo(Full(root,p)).Length))
            {
                var chain=new List<string>();string v=p;
                while(v!=null){chain.Add(v);v=parent[v];}
                chain.Reverse();string why;
                log.AppendLine(MiB(new FileInfo(Full(root,p)).Length)+"  "+string.Join(" -> ",chain)+
                    (reasons.TryGetValue(chain[0],out why)?" [root: "+why+"]":""));
            }
            File.WriteAllText(report,log.ToString());
            EditorUtility.ClearProgressBar();
            if(warnings.Count>0||remove.Count==0)
            {
                RestoreEdited(root,backup,edited);
                File.AppendAllText(report,"\nNo assets moved; original construction settings restored.\n");
                EditorUtility.DisplayDialog("Northern Post",
                    warnings.Count>0?"Potential runtime or scan risk. No files moved; original commands restored. See report.":
                    "No removable buildings found. Original commands restored. See dependency chains.","OK");
                EditorUtility.RevealInFinder(report);return;
            }
            if(!EditorUtility.DisplayDialog("Northern Post",
                "Proposed reversible cleanup: "+remove.Count+" assets, "+MiB(bytes)+
                ". Outside Buildings: "+remove.Count(p=>!IsBuilding(p))+
                ". No scenes or scripts will be moved. Report: "+report+
                "\n\nMove to backup and test gameplay?","Move to backup","Report only"))
            {RestoreEdited(root,backup,edited);File.AppendAllText(report,"\nCancelled: original commands restored.\n");EditorUtility.RevealInFinder(report);return;}
            AssetDatabase.DisallowAutoRefresh();
            try
            {
                foreach(string p in remove.OrderBy(p=>p,C))
                {
                    Move(Full(root,p),Full(backup,p),moved);
                    Move(Full(root,p)+".meta",Full(backup,p)+".meta",moved);
                }
            }
            catch
            {
                foreach(var pair in moved.AsEnumerable().Reverse())
                    if(File.Exists(pair.Value)&&!File.Exists(pair.Key))File.Move(pair.Value,pair.Key);
                throw;
            }
            finally{AssetDatabase.AllowAutoRefresh();AssetDatabase.Refresh();}
            File.AppendAllText(report,"\nQUARANTINE COMPLETE. "+remove.Count+" assets moved.\n");
            EditorUtility.DisplayDialog("Northern Post","Moved "+MiB(bytes)+". Test game before publishing.\n"+backup,"OK");
            EditorUtility.RevealInFinder(report);
        }
        catch(Exception ex)
        {
            try
            {
                foreach(var pair in moved.AsEnumerable().Reverse())
                    if(File.Exists(pair.Value)&&!File.Exists(pair.Key))File.Move(pair.Value,pair.Key);
                RestoreEdited(root,backup,edited);
            }
            catch(Exception restoreEx){Debug.LogError("Backup restore needs manual review: "+restoreEx);}
            Debug.LogError("Northern Post cleanup stopped: "+ex);
            EditorUtility.DisplayDialog("Northern Post","Stopped: "+ex.Message+"\nBackup: "+backup,"OK");
        }
        finally{EditorUtility.ClearProgressBar();}
    }
    static readonly HashSet<string> LegacyMenus=new HashSet<string>(new[]{
        "Assets/Buildings/Actions/ShowLogistics.asset",
        "Assets/Buildings/Actions/ShowProductionBuildings.asset",
        "Assets/Buildings/Actions/ShowRecruitBuildings.asset"
    },C);
    static bool IsConstruction(UnityEngine.Object obj)
    {
        if(obj==null)return false;
        string p=AssetDatabase.GetAssetPath(obj);
        return LegacyMenus.Contains(p) ||
            (p.StartsWith("Assets/Buildings/Actions/Build/",StringComparison.OrdinalIgnoreCase) &&
             obj.GetType().Name=="BuildBuildingAction");
    }
    static int FilterCommands(GameObject go,List<string> log,string path,bool scene)
    {
        int n=0;
        foreach(MonoBehaviour mb in go.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if(mb==null)continue;
            // Only CommonActions' command array; leave all other serialized fields intact.
            Type t=mb.GetType();
            while(t!=null && t.Name!="CommonActions")t=t.BaseType;
            if(t==null)continue;
            var so=new SerializedObject(mb);
            var arr=so.FindProperty("<Actions>k__BackingField") ?? so.FindProperty("Actions");
            if(arr==null||!arr.isArray)continue;
            int local=0;
            for(int i=arr.arraySize-1;i>=0;i--)
            {
                var el=arr.GetArrayElementAtIndex(i);
                if(el.propertyType!=SerializedPropertyType.ObjectReference||!IsConstruction(el.objectReferenceValue))continue;
                string item=AssetDatabase.GetAssetPath(el.objectReferenceValue);
                int old=arr.arraySize;
                arr.DeleteArrayElementAtIndex(i);
                if(arr.arraySize==old)arr.DeleteArrayElementAtIndex(i);
                if(arr.arraySize!=old-1)throw new Exception("Could not remove command: "+item);
                log.Add(path+" / "+mb.gameObject.name+" removed "+item);
                local++;n++;
            }
            if(local>0)
            {
                so.ApplyModifiedPropertiesWithoutUndo();
                if(scene && PrefabUtility.IsPartOfPrefabInstance(mb))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(mb);
                EditorUtility.SetDirty(mb);
            }
        }
        return n;
    }
    static void BackupEditable(string root,string backup,string p,List<string> edited)
    {
        if(edited.Contains(p,C))return;
        if(!File.Exists(Full(root,p))||!File.Exists(Full(root,p)+".meta"))
            throw new Exception("Cannot back up "+p);
        string dest=Full(Path.Combine(backup,"OriginalEditedFiles"),p);
        Directory.CreateDirectory(Path.GetDirectoryName(dest));
        File.Copy(Full(root,p),dest);
        File.Copy(Full(root,p)+".meta",dest+".meta");
        edited.Add(p);
    }
    static void PatchConstruction(string root,string backup,List<string> edited,List<string> log)
    {
        var prefabs=new[]{
            "Assets/Buildings/CommandCenter/CommandPost.prefab",
            "Assets/Buildings/MilitaryBarracks/MilitaryBarracks.prefab"
        };
        const string scenePath="Assets/Scenes/Game_Simple.unity";
        if(!File.Exists(Full(root,scenePath))||prefabs.Any(p=>!File.Exists(Full(root,p))))
            throw new Exception("Expected working scene or buildings not found.");
        // Back up before touching any scene or prefab.
        foreach(string p in prefabs.Concat(new[]{scenePath}))BackupEditable(root,backup,p,edited);
        int n=0;
        foreach(string p in prefabs)
        {
            var go=PrefabUtility.LoadPrefabContents(p);
            try
            {
                int count=FilterCommands(go,log,p,false);
                if(count>0)
                {
                    bool ok;
                    PrefabUtility.SaveAsPrefabAsset(go,p,out ok);
                    if(!ok)throw new Exception("Could not save prefab "+p);
                    n+=count;
                }
            }
            finally{PrefabUtility.UnloadPrefabContents(go);}
        }
        var sc=SceneManager.GetSceneByPath(scenePath);
        bool opened=!sc.IsValid()||!sc.isLoaded;
        if(opened)sc=EditorSceneManager.OpenScene(scenePath,OpenSceneMode.Additive);
        try
        {
            int sceneCount=0;
            foreach(var go in sc.GetRootGameObjects())sceneCount+=FilterCommands(go,log,scenePath,true);
            if(sceneCount>0)
            {
                EditorSceneManager.MarkSceneDirty(sc);
                if(!EditorSceneManager.SaveScene(sc))throw new Exception("Could not save scene.");
                n+=sceneCount;
            }
        }
        finally{if(opened&&sc.IsValid()&&sc.isLoaded)EditorSceneManager.CloseScene(sc,true);}
        if(n==0)throw new Exception("No matching legacy construction commands found. No cleanup attempted.");
        log.Insert(0,"Removed serialized construction commands: "+n);
        File.WriteAllLines(Path.Combine(backup,"ConstructionPatch.txt"),log);
    }
    static void RestoreEdited(string root,string backup,List<string> edited)
    {
        if(edited.Count==0)return;
        // Reopen any edited loaded scene after restoring original bytes so the Unity
        // in-memory version cannot accidentally overwrite the restored scene.
        string scenePath="Assets/Scenes/Game_Simple.unity";
        var sc=SceneManager.GetSceneByPath(scenePath);
        bool loaded=sc.IsValid()&&sc.isLoaded;
        bool active=loaded&&SceneManager.GetActiveScene()==sc;
        if(loaded)
        {
            if(SceneManager.sceneCount==1)EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Additive);
            EditorSceneManager.CloseScene(sc,true);
        }
        foreach(string p in edited)
        {
            string src=Full(Path.Combine(backup,"OriginalEditedFiles"),p);
            File.Copy(src,Full(root,p),true);
            File.Copy(src+".meta",Full(root,p)+".meta",true);
        }
        AssetDatabase.Refresh();
        if(loaded)
        {
            var reopened=EditorSceneManager.OpenScene(scenePath,OpenSceneMode.Additive);
            if(active)SceneManager.SetActiveScene(reopened);
        }
    }
    static void Move(string from,string to,List<KeyValuePair<string,string>> moved)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to));File.Move(from,to);
        moved.Add(new KeyValuePair<string,string>(from,to));
    }
}

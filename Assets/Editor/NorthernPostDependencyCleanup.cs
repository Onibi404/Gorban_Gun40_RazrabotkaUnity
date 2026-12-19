using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class NorthernPostDependencyCleanup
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

    [MenuItem("Tools/Northern Post/Analyze building dependency chains and clean")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
            EditorApplication.isUpdating) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        AssetDatabase.SaveAssets();
        string root = Directory.GetParent(Application.dataPath).FullName;
        string backup = Path.Combine(Directory.GetParent(root).FullName,
            Path.GetFileName(root) + "_DependencyBackup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff"));
        string report = Path.Combine(backup, "BuildingDependencyChains.txt");
        var moved = new List<KeyValuePair<string,string>>();
        try
        {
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
                    if(path.EndsWith("/NorthernPostDependencyCleanup.cs",StringComparison.OrdinalIgnoreCase) ||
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
                EditorUtility.DisplayDialog("Northern Post",
                    warnings.Count>0?"Potential runtime or scan risk. No files moved. See report.":
                    "All buildings remain connected to protected roots. See dependency chains.","OK");
                EditorUtility.RevealInFinder(report);return;
            }
            if(!EditorUtility.DisplayDialog("Northern Post",
                "Proposed reversible cleanup: "+remove.Count+" assets, "+MiB(bytes)+
                ". Outside Buildings: "+remove.Count(p=>!IsBuilding(p))+
                ". No scenes or scripts will be moved. Report: "+report+
                "\n\nMove to backup and test gameplay?","Move to backup","Report only"))
            {EditorUtility.RevealInFinder(report);return;}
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
            Debug.LogError("Northern Post cleanup stopped: "+ex);
            EditorUtility.DisplayDialog("Northern Post","Stopped: "+ex.Message+"\nBackup: "+backup,"OK");
        }
        finally{EditorUtility.ClearProgressBar();}
    }
    static void Move(string from,string to,List<KeyValuePair<string,string>> moved)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to));File.Move(from,to);
        moved.Add(new KeyValuePair<string,string>(from,to));
    }
}

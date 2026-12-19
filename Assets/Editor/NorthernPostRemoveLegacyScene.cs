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

public static class NorthernPostRemoveLegacyScene
{
    private const string OldScene = "Assets/Scenes/Game.unity";
    private const string OldFolder = "Assets/Scenes/Game";
    private const string NewScene = "Assets/Scenes/Game_Simple.unity";
    private const string NewFolder = "Assets/Scenes/Game_Simple/SceneData";
    private const string MenuScene = "Assets/Scenes/Menu.unity";

    private static readonly string[] OldSceneLoadSignatures =
    {
        "SceneManager.LoadScene(\"Game\")",
        "SceneManager.LoadSceneAsync(\"Game\")",
        "StartCoroutine(nameof(FadeOut), \"Game\")"
    };

    private static readonly string[] NewSceneLoadSignatures =
    {
        "SceneManager.LoadScene(\"Game_Simple\")",
        "SceneManager.LoadSceneAsync(\"Game_Simple\")",
        "StartCoroutine(nameof(FadeOut), \"Game_Simple\")"
    };

    [MenuItem("Tools/Northern Post/FINAL - Remove old Game scene and folder")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorUtility.DisplayDialog("Northern Post", "Выйди из Play и дождись завершения импорта / компиляции.", "OK");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;

        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(NewScene) == null ||
            AssetDatabase.LoadAssetAtPath<SceneAsset>(MenuScene) == null)
        {
            EditorUtility.DisplayDialog("Northern Post", "Не найдены обе рабочие сцены: Menu и Game_Simple. Изменений нет.", "OK");
            return;
        }

        Scene openedOldScene = SceneManager.GetSceneByPath(OldScene);
        if (openedOldScene.IsValid() && openedOldScene.isLoaded)
        {
            EditorUtility.DisplayDialog("Northern Post", "Сначала открой Game_Simple: старая Game.unity сейчас загружена в Hierarchy.", "OK");
            return;
        }

        string projectPath = Directory.GetParent(Application.dataPath).FullName;
        string backupPath = Path.Combine(Directory.GetParent(projectPath).FullName,
            "NorthernPost_LegacySceneBackup_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        string reportPath = Path.Combine(projectPath, "NorthernPost_SceneCleanup_Report.txt");
        var report = new List<string>
        {
            "NORTHERN POST — OLD SCENE REMOVAL",
            "Date: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            "Project: " + projectPath,
            "Backup: " + backupPath,
            ""
        };

        var oldFolderAssets = new List<string>();
        var toMove = new List<string>();
        bool oldSceneExists = AssetDatabase.LoadAssetAtPath<SceneAsset>(OldScene) != null;
        bool oldFolderExists = AssetDatabase.IsValidFolder(OldFolder);

        try
        {
            if (oldFolderExists)
            {
                // GetAllAssetPaths is the authoritative list for imported assets.
                oldFolderAssets = AssetDatabase.GetAllAssetPaths()
                    .Where(p => p.StartsWith(OldFolder + "/", StringComparison.Ordinal) &&
                                !AssetDatabase.IsValidFolder(p))
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .ToList();

                var needed = new HashSet<string>(AssetDatabase.GetDependencies(
                    new[] { MenuScene, NewScene }, true), StringComparer.Ordinal);

                // These references are present in the supplied, working version of Game_Simple.
                // Retain them even if a future Unity import does not report them as dependencies.
                string[] knownSceneData =
                {
                    OldFolder + "/LightingData.asset",
                    OldFolder + "/NavMesh-Floor.asset"
                };
                foreach (string asset in oldFolderAssets)
                {
                    if (needed.Contains(asset) || knownSceneData.Contains(asset))
                        toMove.Add(asset);
                }
            }
        }
        catch (Exception e)
        {
            EditorUtility.DisplayDialog("Northern Post", "Не удалось проверить зависимости. Ничего не удалено:\n" + e.Message, "OK");
            return;
        }

        string msg =
            "Рабочие сцены: Menu и Game_Simple.\n\n" +
            "Старая Game.unity: " + (oldSceneExists ? "будет удалена" : "уже отсутствует") + "\n" +
            "Старая папка Game: " + oldFolderAssets.Count + " ресурсов, из них " +
            toMove.Count + " будут перенесены с сохранением GUID.\n\n" +
            "Перед удалением будут сохранены резервные копии вне проекта.\n" +
            "Ссылки на старое имя сцены в скриптах загрузки будут заменены на Game_Simple.";

        if (!EditorUtility.DisplayDialog("Northern Post — удаление старой сцены", msg,
                "Создать копию и очистить", "Отмена"))
            return;

        try
        {
            // Make a complete backup before editing anything.
            Directory.CreateDirectory(backupPath);
            BackupAsset(OldScene, projectPath, backupPath);
            BackupDirectory(OldFolder, projectPath, backupPath);
            BackupAsset(NewScene, projectPath, backupPath);
            BackupAsset(MenuScene, projectPath, backupPath);
            BackupDirectory("Assets/Scripts", projectPath, backupPath);
            BackupFile(Path.Combine(projectPath, "ProjectSettings/EditorBuildSettings.asset"),
                       Path.Combine(backupPath, "ProjectSettings/EditorBuildSettings.asset"));
        }
        catch (Exception e)
        {
            EditorUtility.DisplayDialog("Northern Post", "Резервная копия не создана. Ничего не удалено:\n" + e.Message, "OK");
            return;
        }

        var moved = new List<KeyValuePair<string, string>>();
        int deletedOldFiles = 0;
        int rewrittenLoads = 0;
        bool removedScene = false;
        bool removedFolder = false;
        bool failed = false;

        try
        {
            EditorUtility.DisplayProgressBar("Northern Post", "Готовлю папки для переноса", 0.1f);
            if (toMove.Count > 0)
            {
                EnsureFolder(NewFolder);
                foreach (string src in toMove)
                {
                    string relative = src.Substring((OldFolder + "/").Length);
                    string dest = NewFolder + "/" + relative;
                    EnsureFolder(Path.GetDirectoryName(dest).Replace('\\', '/'));
                    if (!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(dest)))
                        throw new IOException("Целевой путь уже занят: " + dest);
                    string validation = AssetDatabase.ValidateMoveAsset(src, dest);
                    if (!string.IsNullOrEmpty(validation))
                        throw new IOException("Нельзя перенести " + src + ": " + validation);
                }

                for (int i = 0; i < toMove.Count; i++)
                {
                    string src = toMove[i];
                    string relative = src.Substring((OldFolder + "/").Length);
                    string dest = NewFolder + "/" + relative;
                    EditorUtility.DisplayProgressBar("Northern Post", "Переношу необходимые файлы", 0.2f + 0.4f * (i + 1f) / toMove.Count);
                    string error = AssetDatabase.MoveAsset(src, dest);
                    if (!string.IsNullOrEmpty(error))
                        throw new IOException("AssetDatabase.MoveAsset: " + error);
                    moved.Add(new KeyValuePair<string, string>(src, dest));
                    report.Add("MOVED " + src + " -> " + dest);
                }
            }

            // Update only scene-loading string literals, not unrelated occurrences of 'Game'.
            string scriptsDir = Path.Combine(projectPath, "Assets/Scripts");
            if (Directory.Exists(scriptsDir))
            {
                foreach (string file in Directory.GetFiles(scriptsDir, "*.cs", SearchOption.AllDirectories))
                {
                    string content = File.ReadAllText(file);
                    string updated = content;
                    for (int i = 0; i < OldSceneLoadSignatures.Length; i++)
                    {
                        if (updated.Contains(OldSceneLoadSignatures[i]))
                        {
                            updated = updated.Replace(OldSceneLoadSignatures[i], NewSceneLoadSignatures[i]);
                            rewrittenLoads++;
                        }
                    }
                    if (updated != content)
                    {
                        File.WriteAllText(file, updated, new UTF8Encoding(false));
                        report.Add("UPDATED SCRIPT " + file.Substring(projectPath.Length + 1));
                    }
                }
            }

            // Make the two target scenes the only scenes in the active Build Profile.
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(MenuScene, true),
                new EditorBuildSettingsScene(NewScene, true)
            };

            EditorUtility.DisplayProgressBar("Northern Post", "Удаляю старую сцену и остатки", 0.8f);
            if (oldSceneExists)
            {
                if (!AssetDatabase.DeleteAsset(OldScene))
                    throw new IOException("Не удалось удалить " + OldScene);
                removedScene = true;
                report.Add("DELETED " + OldScene);
            }

            // All scene-referenced assets have already been moved. The remaining files belong
            // to the old scene only. Keep the outside-project backup for recovery.
            if (oldFolderExists)
            {
                deletedOldFiles = oldFolderAssets.Count - moved.Count;
                if (!AssetDatabase.DeleteAsset(OldFolder))
                    throw new IOException("Не удалось удалить " + OldFolder);
                removedFolder = true;
                report.Add("DELETED DIRECTORY " + OldFolder);
            }

            EditorUtility.DisplayProgressBar("Northern Post", "Сохраняю изменения", 0.95f);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            report.Add("RESULT: SUCCESS");
        }
        catch (Exception e)
        {
            failed = true;
            report.Add("RESULT: ERROR " + e);
            Debug.LogError("Northern Post scene cleanup failed: " + e);
            // A move error occurs before scene deletion. Try to restore original GUID paths.
            if (!removedScene && !removedFolder)
            {
                for (int i = moved.Count - 1; i >= 0; i--)
                {
                    string err = AssetDatabase.MoveAsset(moved[i].Value, moved[i].Key);
                    if (!string.IsNullOrEmpty(err))
                        report.Add("ROLLBACK FAILED " + moved[i].Value + " : " + err);
                }
                report.Add("Rollback attempted for asset moves; full backup is at " + backupPath);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            report.Add("");
            report.Add("Old scene removed: " + removedScene);
            report.Add("Old folder removed: " + removedFolder);
            report.Add("Assets moved: " + moved.Count);
            report.Add("Old-scene-only assets deleted: " + (removedFolder ? deletedOldFiles : 0));
            report.Add("Script scene-loader updates: " + rewrittenLoads);
            report.Add("Build scenes: Menu, Game_Simple");
            report.Add("Backup: " + backupPath);
            File.WriteAllLines(reportPath, report.ToArray(), new UTF8Encoding(false));
            EditorUtility.DisplayDialog("Northern Post — сцены",
                (failed ? "Очистка прервана — смотри отчёт." : "Очистка старой сцены завершена.") +
                "\n\nУдалена Game.unity: " + removedScene +
                "\nУдалена папка Game: " + removedFolder +
                "\nПеренесено зависимостей: " + moved.Count +
                "\nИсправлено загрузок сцены: " + rewrittenLoads +
                "\n\nОтчёт: " + reportPath +
                "\nРезервная копия: " + backupPath,
                "OK");
        }
    }

    private static void EnsureFolder(string assetFolder)
    {
        string current = "Assets";
        string[] pieces = assetFolder.Replace('\\', '/').Split('/');
        if (pieces.Length == 0 || pieces[0] != "Assets")
            throw new ArgumentException("Путь Unity должен начинаться с Assets: " + assetFolder);
        for (int i = 1; i < pieces.Length; i++)
        {
            if (pieces[i].Length == 0) continue;
            string next = current + "/" + pieces[i];
            if (!AssetDatabase.IsValidFolder(next))
            {
                string guid = AssetDatabase.CreateFolder(current, pieces[i]);
                if (string.IsNullOrEmpty(guid) || !AssetDatabase.IsValidFolder(next))
                    throw new IOException("Не удалось создать папку в AssetDatabase: " + next);
            }
            current = next;
        }
    }

    private static void BackupDirectory(string assetDir, string project, string backup)
    {
        string src = Path.Combine(project, assetDir.Replace('/', Path.DirectorySeparatorChar));
        string dest = Path.Combine(backup, assetDir.Replace('/', Path.DirectorySeparatorChar));
        if (Directory.Exists(src))
        {
            foreach (string file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(src.Length).TrimStart(Path.DirectorySeparatorChar);
                BackupFile(file, Path.Combine(dest, relative));
            }
            BackupFile(src + ".meta", dest + ".meta");
        }
    }

    private static void BackupAsset(string assetPath, string project, string backup)
    {
        string rel = assetPath.Replace('/', Path.DirectorySeparatorChar);
        BackupFile(Path.Combine(project, rel), Path.Combine(backup, rel));
        BackupFile(Path.Combine(project, rel + ".meta"), Path.Combine(backup, rel + ".meta"));
    }

    private static void BackupFile(string src, string dest)
    {
        if (!File.Exists(src)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(dest));
        File.Copy(src, dest, true);
    }
}
#endif

using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

public static class NorthernPostEnemyAISetup
{
    [MenuItem("Tools/Northern Post/AI - Configure enemy behavior")]
    private static void Configure()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlaying || scene.path != "Assets/Scenes/Game_Simple.unity")
        {
            EditorUtility.DisplayDialog("Northern Post AI", "Open Game_Simple and exit Play mode.", "OK");
            return;
        }

        int enemies = 0;
        int added = 0;
        int alreadyPresent = 0;
        int agentsAdded = 0;
        int enabled = 0;
        foreach (EnemyController enemy in Resources.FindObjectsOfTypeAll<EnemyController>())
        {
            if (enemy == null || enemy.gameObject.scene != scene)
                continue;

            enemies++;
            NavMeshAgent agent = enemy.GetComponent<NavMeshAgent>();
            if (agent == null)
            {
                agent = Undo.AddComponent<NavMeshAgent>(enemy.gameObject);
                agentsAdded++;
            }
            if (!agent.enabled)
            {
                Undo.RecordObject(agent, "Enable enemy navigation");
                agent.enabled = true;
                enabled++;
            }
            Undo.RecordObject(agent, "Set enemy patrol speed");
            agent.speed = 2.5f;
            agent.acceleration = Mathf.Max(8f, agent.acceleration);
            EditorUtility.SetDirty(agent);

            NorthernPostEnemyAI ai = enemy.GetComponent<NorthernPostEnemyAI>();
            if (ai == null)
            {
                ai = Undo.AddComponent<NorthernPostEnemyAI>(enemy.gameObject);
                added++;
            }
            else
            {
                alreadyPresent++;
            }

            Undo.RecordObject(ai, "Configure enemy patrol");
            SerializedObject so = new SerializedObject(ai);
            so.FindProperty("patrolRadius").floatValue = 6f;
            so.FindProperty("pauseAtWaypoint").floatValue = 0.5f;
            so.FindProperty("moveSpeed").floatValue = 2.5f;
            so.FindProperty("detectionRadius").floatValue = 11f;
            so.FindProperty("maximumDistanceFromPost").floatValue = 21f;
            so.ApplyModifiedProperties();
            ai.enabled = true;
            EditorUtility.SetDirty(ai);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        string report = "Enemies found: " + enemies + "\n" +
                        "AI components added: " + added + "\n" +
                        "Existing AI components updated: " + alreadyPresent + "\n" +
                        "NavMeshAgents added: " + agentsAdded + "\n" +
                        "Disabled NavMeshAgents enabled: " + enabled + "\n\n" +
                        "Press Play. Active enemies will log '[Northern Post AI] ... ACTIVE' " +
                        "and immediately begin patrol.";
        Debug.Log("[Northern Post AI setup] " + report);
        EditorUtility.DisplayDialog("Northern Post AI - setup result", report, "OK");
    }
}

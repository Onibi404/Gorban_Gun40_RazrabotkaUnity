using UnityEngine;
using UnityEngine.SceneManagement;
using Zenject;

/// <summary>Checks mission objectives and handles result screens and scene transitions.</summary>
public class CourseMissionController : MonoBehaviour
{
    [Header("Scene objects")]
    [SerializeField] private CourseResourceDelivery resourceSystem;
    [SerializeField] private Transform commandPost;

    [Header("Mission conditions")]
    [SerializeField] private bool loseWhenAllAlliesDie = true;
    [SerializeField] private bool loseWhenCommandPostDies = true;
    [SerializeField] private float checkEverySeconds = 0.25f;

    [Header("Mission HUD")]
    [SerializeField] private bool displayHUD = true;

    private EnemyController[] missionEnemies;
    private BaseUnit[] missionAllies;
    private int originalEnemies;
    private int originalAllies;
    private float nextCheck;
    private bool finished;
    private bool won;
    private string resultText;

    [Inject]
    private void Construct(CourseResourceDelivery delivery)
    {
        if (resourceSystem == null) resourceSystem = delivery;
    }

    private void Start()
    {
        if (resourceSystem == null)
            resourceSystem = FindFirstObjectByType<CourseResourceDelivery>();

        missionEnemies = FindObjectsByType<EnemyController>(FindObjectsSortMode.None);
        BaseUnit[] allUnits = FindObjectsByType<BaseUnit>(FindObjectsSortMode.None);
        var allies = new System.Collections.Generic.List<BaseUnit>();
        foreach (BaseUnit unit in allUnits)
            if (unit != null && unit.CompareTag("Player") && !(unit is EnemyController))
                allies.Add(unit);
        missionAllies = allies.ToArray();
        originalEnemies = missionEnemies.Length;
        originalAllies = missionAllies.Length;

        if (resourceSystem == null)
            Debug.LogError("CourseMissionController: assign ResourceSystem (CourseResourceDelivery).", this);
        if (commandPost == null)
            Debug.LogError("CourseMissionController: assign CommandPost Transform.", this);
        if (originalEnemies == 0)
            Debug.LogWarning("CourseMissionController: no enemies found at mission start.", this);
        if (originalAllies == 0)
            Debug.LogWarning("CourseMissionController: no allied soldiers found at mission start.", this);
    }

    private int RemainingEnemies()
    {
        int alive = 0;
        if (missionEnemies == null)
            return 0;
        foreach (EnemyController enemy in missionEnemies)
            if (enemy != null && !enemy.isDead)
                alive++;
        return alive;
    }

    private int RemainingAllies()
    {
        int alive = 0;
        if (missionAllies == null)
            return 0;
        foreach (BaseUnit ally in missionAllies)
            if (ally != null && !ally.isDead)
                alive++;
        return alive;
    }

    private void Update()
    {
        if (finished || Time.unscaledTime < nextCheck)
            return;

        nextCheck = Time.unscaledTime + Mathf.Max(0.1f, checkEverySeconds);

        bool baseDestroyed = commandPost == null;
        if (!baseDestroyed)
        {
            BaseBuilding building = commandPost.GetComponent<BaseBuilding>();
            baseDestroyed = building != null && building.isDead;
        }

        if ((loseWhenCommandPostDies && baseDestroyed) ||
            (loseWhenAllAlliesDie && originalAllies > 0 && RemainingAllies() == 0))
        {
            Complete(false);
            return;
        }

        if (resourceSystem != null && resourceSystem.GoalReached &&
            originalEnemies > 0 && RemainingEnemies() == 0)
            Complete(true);
    }

    private void Complete(bool victory)
    {
        finished = true;
        won = victory;
        resultText = won ? "ПОБЕДА! Пост восстановлен" : "ПОРАЖЕНИЕ";
        Debug.Log("[Mission] " + resultText, this);
        Time.timeScale = 0f;
    }

    private void OnGUI()
    {
        if (!displayHUD)
            return;

        float scale = Mathf.Clamp(Screen.width / 1000f, 0.75f, 2.2f);
        Matrix4x4 prevMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        try
        {
            int delivered = resourceSystem != null ? resourceSystem.Delivered : 0;
            int required = resourceSystem != null ? resourceSystem.RequiredDeliveries : 3;
            GUI.Box(new Rect(12, 66, 310, 65), "СЕВЕРНЫЙ ПОСТ");
            GUI.Label(new Rect(25, 87, 295, 22), "Металл: " + Mathf.Min(delivered, required) + "/" + required +
                      "     Врагов осталось: " + RemainingEnemies());

            if (!finished)
                return;

            Rect popup = new Rect(Screen.width / scale / 2f - 190,
                                  Screen.height / scale / 2f - 78, 380, 156);
            GUI.Box(popup, resultText);
            GUI.Label(new Rect(popup.x + 30, popup.y + 44, 325, 28),
                      won ? "Все цели миссии выполнены." : "Попробуй ещё раз.");
            if (GUI.Button(new Rect(popup.x + 22, popup.y + 95, 152, 44), "Повторить"))
                RestartMission();
            if (Application.CanStreamedLevelBeLoaded("Menu") &&
                GUI.Button(new Rect(popup.x + 204, popup.y + 95, 152, 44), "Главное меню"))
                GoToMenu();
        }
        finally
        {
            GUI.matrix = prevMatrix;
        }
    }

    private void RestartMission()
    {
        var scene = SceneManager.GetActiveScene();
        if (scene.buildIndex < 0)
        {
            Debug.LogError("Add Game_Simple to Build Profiles > Scene List before using Restart.", this);
            return;
        }
        Time.timeScale = 1f;
        SceneManager.LoadScene(scene.buildIndex);
    }

    private void GoToMenu()
    {
        Time.timeScale = 1f;
        SceneManager.LoadScene("Menu");
    }
}

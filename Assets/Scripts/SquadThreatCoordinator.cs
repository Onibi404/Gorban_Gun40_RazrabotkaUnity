using UnityEngine;

/// <summary>Makes a configured group respond to an enemy spotted by any of its members.</summary>
[DisallowMultipleComponent]
public sealed class SquadThreatCoordinator : MonoBehaviour
{
    [SerializeField] private bool enableAutomaticEngagement = false;
    [SerializeField, Min(1f)] private float detectionRadius = 10f;
    [SerializeField, Min(0.1f)] private float checkInterval = 0.5f;
    private BaseAttacker[] allies;
    private EnemyController[] enemies;
    private EnemyController currentTarget;
    private float nextCheck;

    private void Start()
    {
        var units = FindObjectsByType<BaseAttacker>(FindObjectsSortMode.None);
        var group = new System.Collections.Generic.List<BaseAttacker>();
        foreach (var unit in units)
            if (unit != null && unit.CompareTag("Player") && !(unit is EnemyController))
                group.Add(unit);
        allies = group.ToArray();
        enemies = FindObjectsByType<EnemyController>(FindObjectsSortMode.None);
    }

    private void Update()
    {
        if (!enableAutomaticEngagement || Time.time < nextCheck) return;
        nextCheck = Time.time + checkInterval;
        if (currentTarget != null && !currentTarget.isDead) return;
        currentTarget = null;
        foreach (var enemy in enemies)
        {
            if (enemy == null || enemy.isDead) continue;
            foreach (var ally in allies)
            {
                if (ally == null || ally.isDead) continue;
                Vector3 d = enemy.transform.position - ally.transform.position;
                d.y = 0;
                if (d.sqrMagnitude > detectionRadius * detectionRadius) continue;
                currentTarget = enemy;
                break;
            }
            if (currentTarget != null) break;
        }
        if (currentTarget == null) return;
        foreach (var ally in allies)
            if (ally != null && !ally.isDead)
                ally.Attack(currentTarget);
    }
}

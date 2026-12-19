using System.Collections.Generic;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

/// <summary>Issues group patrol commands along five ordered waypoints.</summary>
public sealed class CommandController : MonoBehaviour
{
    [Header("Squad patrol")]
    [SerializeField, Min(0.8f)] private float formationSpacing = 1.7f;
    [SerializeField, Min(0.5f)] private float arrivalRadius = 1.6f;
    [SerializeField, Min(0f)] private float waitAtEachPoint = 0.6f;
    [SerializeField, Min(5f)] private float maxTravelSeconds = 35f;
    [SerializeField, Min(0.5f)] private float navMeshSearchRadius = 3f;
    [SerializeField, Min(0f)] private float returnAfterCombatDelay = 1.2f;
    [SerializeField] private bool logProgress = true;

    private sealed class PatrolMember
    {
        public BaseAttacker unit;
        public NavMeshAgent navigation;
        public BehaviorGraphAgent graph;
        public Vector3 orderedDestination;
        public float combatFinishedAt = -1f;
    }

    private sealed class PatrolSquad
    {
        public readonly List<PatrolMember> members = new List<PatrolMember>();
        public Vector3[] route;
        public int waypointIndex;
        public float sentAt;
        public float readyAt = -1f;
    }

    private readonly List<PatrolSquad> squads = new List<PatrolSquad>();

    private void Update()
    {
        if (Keyboard.current != null)
        {
            if (Keyboard.current.pKey.wasPressedThisFrame)
                StartPatrolForSelection();
            if (Keyboard.current.sKey.wasPressedThisFrame)
                StopSelection();
        }

        for (int i = squads.Count - 1; i >= 0; i--)
        {
            PatrolSquad squad = squads[i];
            if (!UpdateSquad(squad))
                squads.RemoveAt(i);
        }
    }

    /// <summary>Also suitable for a mobile UI Button.onClick event.</summary>
    public void StartPatrolForSelection()
    {
        if (!TryReadFiveWaypoints(out Vector3[] route))
            return;

        BaseAttacker[] all = FindObjectsByType<BaseAttacker>(FindObjectsSortMode.None);
        List<BaseAttacker> chosen = new List<BaseAttacker>();

        foreach (BaseAttacker unit in all)
        {
            if (unit != null && unit.isActiveAndEnabled && !unit.isDead &&
                unit.CompareTag("Player") && unit.IsSelected)
                chosen.Add(unit);
        }

        if (chosen.Count == 0)
        {
            Debug.LogWarning("[Patrol] First select one or more friendly soldiers, then press P.", this);
            return;
        }

        PatrolSquad squad = new PatrolSquad { route = route, waypointIndex = 0 };
        foreach (BaseAttacker unit in chosen)
        {
            RemoveSoldierFromPreviousPatrol(unit);
            NavMeshAgent agent = unit.GetComponent<NavMeshAgent>();
            BehaviorGraphAgent graph = unit.GetComponent<BehaviorGraphAgent>();
            if (agent == null || !agent.isOnNavMesh || graph == null)
            {
                Debug.LogWarning("[Patrol] Skipping " + unit.name +
                    ": missing NavMeshAgent/BehaviorGraphAgent or not on NavMesh.", unit);
                continue;
            }
            squad.members.Add(new PatrolMember
            {
                unit = unit, navigation = agent, graph = graph
            });
        }

        if (squad.members.Count == 0)
        {
            Debug.LogWarning("[Patrol] No selected soldiers can navigate on the current NavMesh.", this);
            return;
        }

        squads.Add(squad);
        SendGroupToWaypoint(squad);
        if (logProgress)
            Debug.Log("[Patrol] Squad of " + squad.members.Count +
                " soldiers started: 1 -> 2 -> 3 -> 4 -> 5 -> 1 ...", this);
    }

    /// <summary>Stop all selected soldiers and remove them from any patrol group.</summary>
    public void StopSelection()
    {
        int stopped = 0;
        foreach (BaseAttacker unit in FindObjectsByType<BaseAttacker>(FindObjectsSortMode.None))
        {
            if (unit == null || !unit.isActiveAndEnabled || unit.isDead ||
                !unit.CompareTag("Player") || !unit.IsSelected)
                continue;

            RemoveSoldierFromPreviousPatrol(unit);
            unit.Stop();
            stopped++;
        }
        if (logProgress)
            Debug.Log("[Patrol] Stopped " + stopped + " selected soldiers.", this);
    }

    private bool UpdateSquad(PatrolSquad squad)
    {
        int arrived = 0;
        bool someoneFighting = false;

        for (int i = squad.members.Count - 1; i >= 0; i--)
        {
            PatrolMember member = squad.members[i];
            if (member.unit == null || !member.unit.isActiveAndEnabled || member.unit.isDead ||
                member.navigation == null || !member.navigation.isOnNavMesh || member.graph == null)
            {
                squad.members.RemoveAt(i);
                continue;
            }

            if (!member.graph.GetVariable("UnitActions", out BlackboardVariable<UnitActions> mode))
            {
                Debug.LogWarning("[Patrol] Missing UnitActions blackboard variable on " + member.unit.name, member.unit);
                squad.members.RemoveAt(i);
                continue;
            }

            // Existing combat behavior may interrupt a navigation command.
            // Let its ORIGINAL combat graph finish the fight; then resume the current waypoint.
            if (mode.Value == UnitActions.Attack)
            {
                if (HasCombatTarget(member))
                {
                    member.combatFinishedAt = -1f;
                    someoneFighting = true;
                    continue;
                }
                if (member.combatFinishedAt < 0f)
                    member.combatFinishedAt = Time.time;
                if (Time.time - member.combatFinishedAt < returnAfterCombatDelay)
                {
                    someoneFighting = true;
                    continue;
                }
                IssueMove(member, member.orderedDestination);
            }
            else if (mode.Value != UnitActions.Move)
            {
                // Stop or another order from the normal game: do not fight for control.
                squad.members.RemoveAt(i);
                continue;
            }
            else
            {
                // A manual right-click uses BaseUnit.Move() too. If it changed our
                // destination, release this soldier from patrol, preserving that order.
                if (member.graph.GetVariable("TargetPosition", out BlackboardVariable<Vector3> target) &&
                    Vector3.Distance(target.Value, member.orderedDestination) > 0.65f)
                {
                    squad.members.RemoveAt(i);
                    continue;
                }
            }

            if (HasArrived(member))
                arrived++;
        }

        if (squad.members.Count == 0)
            return false;

        if (someoneFighting)
        {
            // Combat pauses the squad's progress; no soldier gets left behind.
            squad.readyAt = -1f;
            squad.sentAt = Time.time;
            return true;
        }

        bool everyoneArrived = arrived == squad.members.Count;
        bool timeout = Time.time - squad.sentAt >= maxTravelSeconds;
        if (!everyoneArrived && !timeout)
        {
            squad.readyAt = -1f;
            return true;
        }

        if (timeout && !everyoneArrived && squad.readyAt < 0f)
            Debug.LogWarning("[Patrol] Some units could not reach Point_" + (squad.waypointIndex + 1) +
                ". Continuing patrol; check that all points and soldiers are on NavMesh.", this);

        if (squad.readyAt < 0f)
            squad.readyAt = Time.time + waitAtEachPoint;
        if (Time.time < squad.readyAt)
            return true;

        squad.waypointIndex = (squad.waypointIndex + 1) % squad.route.Length;
        SendGroupToWaypoint(squad);
        return true;
    }

    private void SendGroupToWaypoint(PatrolSquad squad)
    {
        squad.sentAt = Time.time;
        squad.readyAt = -1f;
        Vector3 center = squad.route[squad.waypointIndex];
        int count = squad.members.Count;
        int columns = Mathf.CeilToInt(Mathf.Sqrt(count));
        int rows = Mathf.CeilToInt((float)count / columns);

        for (int i = 0; i < count; i++)
        {
            PatrolMember member = squad.members[i];
            float offsetX = (i % columns - (columns - 1) * 0.5f) * formationSpacing;
            float offsetZ = (i / columns - (rows - 1) * 0.5f) * formationSpacing;
            Vector3 desired = center + new Vector3(offsetX, 0f, offsetZ);
            Vector3 target = center;
            if (NavMesh.SamplePosition(desired, out NavMeshHit hit, navMeshSearchRadius, member.navigation.areaMask))
                target = hit.position;

            // Use the normal unit movement command. The behavior graph handles
            // NavMeshAgent movement and walking animation; we only handle the route.
            IssueMove(member, target);
        }

        if (logProgress)
            Debug.Log("[Patrol] Squad moving to Point_" + (squad.waypointIndex + 1), this);
    }

    private static void IssueMove(PatrolMember member, Vector3 destination)
    {
        member.orderedDestination = destination;
        member.combatFinishedAt = -1f;
        member.navigation.isStopped = false;
        member.unit.Move(destination);
    }

    private bool HasArrived(PatrolMember member)
    {
        Vector3 a = member.unit.transform.position;
        Vector3 b = member.orderedDestination;
        float groundDistance = Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
        if (groundDistance <= arrivalRadius)
            return true;
        // NavMesh avoidance may prevent perfect convergence of a crowded group.
        return !member.navigation.pathPending && member.navigation.hasPath &&
               member.navigation.remainingDistance <= Mathf.Max(arrivalRadius, member.navigation.stoppingDistance);
    }

    private static bool HasCombatTarget(PatrolMember member)
    {
        return member.graph.GetVariable("TargetGameObject", out BlackboardVariable<GameObject> enemy) &&
               enemy.Value != null;
    }

    private void RemoveSoldierFromPreviousPatrol(BaseAttacker unit)
    {
        foreach (PatrolSquad group in squads)
            group.members.RemoveAll(member => member.unit == unit);
    }

    private bool TryReadFiveWaypoints(out Vector3[] route)
    {
        route = new Vector3[5];
        for (int i = 0; i < 5; i++)
        {
            Transform point = transform.Find("Point_" + (i + 1));
            if (point == null)
            {
                Debug.LogError("[Patrol] Missing Point_" + (i + 1) +
                    ". Create five direct children of PatrolPoints.", this);
                return false;
            }
            if (!NavMesh.SamplePosition(point.position, out NavMeshHit hit, navMeshSearchRadius, NavMesh.AllAreas))
            {
                Debug.LogError("[Patrol] Point_" + (i + 1) + " is outside the baked NavMesh.", point);
                return false;
            }
            route[i] = hit.position;
        }
        return true;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.15f, 0.85f, 0.95f, 1f);
        for (int i = 1; i <= 5; i++)
        {
            Transform from = transform.Find("Point_" + i);
            Transform to = transform.Find("Point_" + (i == 5 ? 1 : i + 1));
            if (from != null)
                Gizmos.DrawWireSphere(from.position, 0.8f);
            if (from != null && to != null)
                Gizmos.DrawLine(from.position, to.position);
        }
    }
}

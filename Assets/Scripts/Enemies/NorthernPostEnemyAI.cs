using System.Collections;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;

[DisallowMultipleComponent]
[RequireComponent(typeof(EnemyController), typeof(NavMeshAgent))]
public sealed class NorthernPostEnemyAI : MonoBehaviour
{
    private enum EnemyState { Patrol, Chase, Attack, Return }

    [Header("Awareness")]
    [SerializeField, Min(2f)] private float detectionRadius = 11f;
    [SerializeField, Min(3f)] private float maximumDistanceFromPost = 21f;
    [SerializeField, Min(0.1f)] private float awarenessInterval = 0.25f;

    [Header("Patrol")]
    [SerializeField, Min(1.5f)] private float patrolRadius = 6f;
    [SerializeField, Min(0f)] private float pauseAtWaypoint = 0.5f;
    [SerializeField, Min(0.5f)] private float moveSpeed = 2.5f;

    private EnemyController controller;
    private NavMeshAgent agent;
    private BehaviorGraphAgent graph;
    private Animator animator;
    private BaseUnit target;
    private EnemyState state;
    private Vector3 home;
    private float scanAt;
    private float waitUntil;
    private float nextPathRefresh;
    private bool ready;
    private bool warned;

    private IEnumerator Start()
    {
        controller = GetComponent<EnemyController>();
        agent = GetComponent<NavMeshAgent>();
        graph = GetComponent<BehaviorGraphAgent>();
        animator = GetComponentInChildren<Animator>();

        // Allow EnemyController and the existing graph to initialize normally.
        yield return null;

        if (controller == null || agent == null || !agent.enabled)
        {
            Debug.LogWarning($"[Northern Post AI] {name}: missing active EnemyController/NavMeshAgent.", this);
            enabled = false;
            yield break;
        }

        if (!agent.isOnNavMesh &&
            NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 12f, agent.areaMask))
        {
            agent.Warp(hit.position);
        }

        if (!agent.isOnNavMesh)
        {
            Debug.LogWarning($"[Northern Post AI] {name}: no nearby baked NavMesh. " +
                             "Check NavMeshSurface and agent type.", this);
            enabled = false;
            yield break;
        }

        home = transform.position;
        agent.speed = moveSpeed;
        agent.acceleration = Mathf.Max(agent.acceleration, 8f);
        agent.stoppingDistance = 0.25f;
        agent.autoBraking = true;

        // The Behaviour Graph and this component must not drive movement at the same time.
        SetGraphActive(false);
        state = EnemyState.Patrol;
        ready = true;
        scanAt = Time.time + Random.Range(0.05f, awarenessInterval);
        SelectPatrolDestination();
        Debug.Log($"[Northern Post AI] {name}: ACTIVE; patrol started at {home}.", this);
    }

    private void Update()
    {
        if (!ready || agent == null || !agent.isOnNavMesh)
            return;

        if (controller == null || controller.isDead)
        {
            if (animator != null) animator.SetFloat("MoveSpeed", 0f);
            ready = false;
            enabled = false;
            return;
        }

        if (Time.time >= scanAt)
        {
            scanAt = Time.time + awarenessInterval;
            BaseUnit nearby = FindClosestSoldier();
            if (nearby != null && state != EnemyState.Attack && state != EnemyState.Chase)
            {
                target = nearby;
                ChangeToChase();
            }
            else if (state == EnemyState.Chase && nearby != null &&
                     (target == null || target.isDead))
            {
                target = nearby;
            }
        }

        switch (state)
        {
            case EnemyState.Patrol:
                UpdatePatrol();
                break;
            case EnemyState.Chase:
                UpdateChase();
                break;
            case EnemyState.Attack:
                UpdateAttack();
                break;
            case EnemyState.Return:
                UpdateReturn();
                break;
        }

        if (animator != null && state != EnemyState.Attack)
        {
            float speed = agent.velocity.magnitude / Mathf.Max(0.1f, moveSpeed);
            animator.SetFloat("MoveSpeed", Mathf.Clamp01(speed));
        }
    }

    private BaseUnit FindClosestSoldier()
    {
        BaseUnit nearest = null;
        float closestSq = detectionRadius * detectionRadius;

        foreach (BaseUnit unit in FindObjectsByType<BaseUnit>(FindObjectsSortMode.None))
        {
            if (unit == null || !unit.isActiveAndEnabled || unit.isDead ||
                unit is EnemyController || !unit.CompareTag("Player"))
                continue;

            float homeDistance = FlatDistance(unit.transform.position, home);
            if (homeDistance > maximumDistanceFromPost)
                continue;

            Vector3 difference = unit.transform.position - transform.position;
            difference.y = 0;
            if (difference.sqrMagnitude < closestSq)
            {
                closestSq = difference.sqrMagnitude;
                nearest = unit;
            }
        }
        return nearest;
    }

    private void UpdatePatrol()
    {
        if (Time.time < waitUntil || agent.pathPending) return;

        if (!agent.hasPath || agent.remainingDistance <= Mathf.Max(0.65f, agent.stoppingDistance + 0.2f))
        {
            if (waitUntil == 0f)
            {
                Halt();
                waitUntil = Time.time + pauseAtWaypoint;
            }
            else
            {
                waitUntil = 0f;
                SelectPatrolDestination();
            }
        }
    }

    private void SelectPatrolDestination()
    {
        if (!agent.isOnNavMesh) return;

        NavMeshPath path = new NavMeshPath();
        for (int attempt = 0; attempt < 18; attempt++)
        {
            Vector2 offset = Random.insideUnitCircle * patrolRadius;
            Vector3 candidate = home + new Vector3(offset.x, 0, offset.y);
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 3f, agent.areaMask))
                continue;
            if (FlatDistance(transform.position, hit.position) < 1.5f)
                continue;
            if (!agent.CalculatePath(hit.position, path) ||
                path.status != NavMeshPathStatus.PathComplete)
                continue;

            MoveTo(hit.position);
            waitUntil = 0f;
            return;
        }

        if (!warned)
        {
            warned = true;
            Debug.LogWarning($"[Northern Post AI] {name}: could not find a patrol destination on NavMesh.", this);
        }
        waitUntil = Time.time + 1.2f;
    }

    private void ChangeToChase()
    {
        SetGraphActive(false);
        state = EnemyState.Chase;
        nextPathRefresh = 0f;
        waitUntil = 0f;
    }

    private void UpdateChase()
    {
        if (TargetLost())
        {
            ChangeToReturn();
            return;
        }

        float attackRange = controller.AttackInfo != null
            ? Mathf.Max(0.7f, controller.AttackInfo.AttackRange) : 1.5f;
        float distance = FlatDistance(transform.position, target.transform.position);
        if (distance <= attackRange * 0.92f)
        {
            state = EnemyState.Attack;
            Halt();
            if (animator != null) animator.SetFloat("MoveSpeed", 0f);
            SetGraphActive(true);
            controller.Attack(target);
            return;
        }

        if (Time.time >= nextPathRefresh)
        {
            nextPathRefresh = Time.time + 0.25f;
            MoveTo(target.transform.position);
        }
    }

    private void UpdateAttack()
    {
        if (TargetLost())
        {
            ChangeToReturn();
            return;
        }
        float attackRange = controller.AttackInfo != null
            ? Mathf.Max(0.7f, controller.AttackInfo.AttackRange) : 1.5f;
        if (FlatDistance(transform.position, target.transform.position) > attackRange * 1.5f)
        {
            ChangeToChase();
        }
    }

    private bool TargetLost()
    {
        return target == null || !target.isActiveAndEnabled || target.isDead ||
               FlatDistance(target.transform.position, home) > maximumDistanceFromPost ||
               FlatDistance(transform.position, home) > maximumDistanceFromPost + 3f;
    }

    private void ChangeToReturn()
    {
        target = null;
        SetGraphActive(false);
        state = EnemyState.Return;
        waitUntil = 0f;
        MoveTo(home);
    }

    private void UpdateReturn()
    {
        if (agent.pathPending) return;
        if (!agent.hasPath || agent.remainingDistance <= 0.8f)
        {
            state = EnemyState.Patrol;
            Halt();
            waitUntil = Time.time + 0.5f;
        }
        else if (agent.pathStatus == NavMeshPathStatus.PathInvalid)
        {
            MoveTo(home);
        }
    }

    private void MoveTo(Vector3 point)
    {
        if (agent == null || !agent.isOnNavMesh) return;
        agent.isStopped = false;
        if (!agent.SetDestination(point) && !warned)
        {
            warned = true;
            Debug.LogWarning($"[Northern Post AI] {name}: NavMeshAgent rejected a destination.", this);
        }
    }

    private void Halt()
    {
        if (agent == null || !agent.isOnNavMesh) return;
        agent.ResetPath();
        agent.isStopped = true;
    }

    private void SetGraphActive(bool active)
    {
        if (graph != null && graph.enabled != active)
            graph.enabled = active;
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        a.y = 0f;
        b.y = 0f;
        return Vector3.Distance(a, b);
    }

    private void OnDrawGizmosSelected()
    {
        Vector3 center = Application.isPlaying && ready ? home : transform.position;
        Gizmos.color = new Color(0.25f, 0.75f, 0.4f);
        Gizmos.DrawWireSphere(center, patrolRadius);
        Gizmos.color = new Color(1f, 0.65f, 0.1f);
        Gizmos.DrawWireSphere(center, maximumDistanceFromPost);
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, detectionRadius);
    }
}

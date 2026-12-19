using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

/// <summary>
/// Minimal course mission mechanic for Frostfall: select allied units, press G,
/// walk to the nearest resource node, wait, carry a visible crate to the command post,
/// and credit iron only after delivery. Requires original BaseUnit class.
/// Does not modify Frostfall selection, combat, or behavior graphs.
/// </summary>
public class CourseResourceDelivery : MonoBehaviour
{
    [Header("Assign in Inspector")]
    [SerializeField] private Transform commandPost;
    [SerializeField] private Transform[] resourcePoints;

    [Header("Optional Frostfall UI integration")]
    [SerializeField] private SO_Resource ironResource;
    [SerializeField] private ResourceEvent resourceEvent;

    [Header("Mission")]
    [Min(1)] [SerializeField] private int requiredDeliveries = 3;
    [Min(0.1f)] [SerializeField] private float gatheringSeconds = 1.5f;
    [Min(0.5f)] [SerializeField] private float arrivalDistance = 2.3f;
    [Min(5f)] [SerializeField] private float travelTimeout = 35f;

    private readonly HashSet<BaseUnit> workingUnits = new HashSet<BaseUnit>();
    public int Delivered { get; private set; }
    public int RequiredDeliveries => requiredDeliveries;
    public bool GoalReached => Delivered >= requiredDeliveries;

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current.gKey.wasPressedThisFrame)
            GatherSelected();
    }

    /// <summary>Call from the mobile HUD's Gather button. The original G key still works.</summary>
    public void GatherSelected()
    {
        // Stop assigning new jobs once the course objective is complete.
        if (GoalReached)
            return;

        if (commandPost == null || resourcePoints == null || resourcePoints.Length == 0)
        {
            Debug.LogWarning("CourseResourceDelivery: assign Command Post and Resource Points in the Inspector.", this);
            return;
        }

        int assigned = 0;
        BaseUnit[] units = FindObjectsByType<BaseUnit>(FindObjectsSortMode.None);
        foreach (BaseUnit unit in units)
        {
            if (unit == null || !unit.IsSelected || unit.isDead || !unit.CompareTag("Player"))
                continue;
            if (workingUnits.Contains(unit))
                continue;

            Transform source = ClosestResource(unit.transform.position);
            if (source == null)
                continue;

            workingUnits.Add(unit);
            StartCoroutine(CollectAndDeliver(unit, source));
            assigned++;
        }
        if (assigned == 0)
            Debug.Log("CourseResourceDelivery: select an allied soldier not currently collecting, then press G.", this);
    }

    private Transform ClosestResource(Vector3 origin)
    {
        Transform closest = null;
        float closestSqr = float.PositiveInfinity;
        foreach (Transform source in resourcePoints)
        {
            if (source == null || !source.gameObject.activeInHierarchy)
                continue;
            float distance = (source.position - origin).sqrMagnitude;
            if (distance < closestSqr)
            {
                closestSqr = distance;
                closest = source;
            }
        }
        return closest;
    }

    private IEnumerator CollectAndDeliver(BaseUnit unit, Transform source)
    {
        GameObject carriedCrate = null;
        try
        {
            bool arrived = false;
            yield return Travel(unit, source.position, result => arrived = result);
            if (!arrived || unit == null || unit.isDead)
                yield break;

            float elapsed = 0f;
            while (elapsed < gatheringSeconds)
            {
                if (unit == null || unit.isDead)
                    yield break;
                elapsed += Time.deltaTime;
                yield return null;
            }

            carriedCrate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            carriedCrate.name = "CarriedMetal";
            Destroy(carriedCrate.GetComponent<Collider>());
            carriedCrate.transform.SetParent(unit.transform, false);
            carriedCrate.transform.localPosition = new Vector3(0f, 1.7f, 0f);
            carriedCrate.transform.localScale = Vector3.one * 0.32f;

            arrived = false;
            yield return Travel(unit, commandPost.position, result => arrived = result);
            if (!arrived || unit == null || unit.isDead)
                yield break;

            // Concurrent workers may finish after another one completed the objective.
            if (GoalReached)
            {
                unit.Stop();
                yield break;
            }

            Delivered++;
            if (ironResource != null && resourceEvent != null)
                resourceEvent.Raise(new ResourceOP(ironResource, 1, 0));

            Debug.Log("Metal delivered to command post: " + Delivered + "/" + requiredDeliveries, this);
            unit.Stop();
        }
        finally
        {
            if (carriedCrate != null)
                Destroy(carriedCrate);
            if (unit != null)
                workingUnits.Remove(unit);
        }
    }

    private IEnumerator Travel(BaseUnit unit, Vector3 worldDestination, System.Action<bool> done)
    {
        if (unit == null || unit.isDead)
        {
            done(false);
            yield break;
        }

        NavMeshAgent agent = unit.GetComponent<NavMeshAgent>();
        NavMeshHit hit;
        if (agent == null || !agent.isOnNavMesh ||
            !NavMesh.SamplePosition(worldDestination, out hit, 8f, agent.areaMask))
        {
            Debug.LogWarning("Cannot find NavMesh near resource/base for " + unit.name, this);
            done(false);
            yield break;
        }

        // Uses Frostfall's own movement command; Behavior Graph controls the agent.
        unit.Move(hit.position);
        float deadline = Time.time + travelTimeout;
        float range = Mathf.Max(arrivalDistance, agent.stoppingDistance + agent.radius);

        while (unit != null && !unit.isDead && Time.time < deadline)
        {
            Vector3 difference = unit.transform.position - hit.position;
            difference.y = 0f;
            if (difference.sqrMagnitude <= range * range)
            {
                done(true);
                yield break;
            }
            yield return null;
        }

        Debug.LogWarning("Unit could not reach resource/base: " + (unit != null ? unit.name : "destroyed unit"), this);
        done(false);
    }
}

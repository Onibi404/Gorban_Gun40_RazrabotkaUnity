using UnityEngine;
using Zenject;

/// <summary>Binds the existing scene components without creating duplicates.</summary>
public sealed class NorthernPostSceneInstaller : MonoInstaller
{
    [SerializeField] private CourseResourceDelivery resourceDelivery;
    [SerializeField] private CommandController commandController;
    [SerializeField] private PlayerController playerController;
    [SerializeField] private CourseMissionController missionController;
    [SerializeField] private CourseMobileControls mobileControls;
    [SerializeField] private CommandCenterEntity commandCenter;
    [SerializeField] private Camera gameplayCamera;

    public void Configure(CourseResourceDelivery resource, CommandController patrol,
        PlayerController player, CourseMissionController mission, CourseMobileControls mobile,
        CommandCenterEntity center, Camera camera)
    {
        resourceDelivery = resource;
        commandController = patrol;
        playerController = player;
        missionController = mission;
        mobileControls = mobile;
        commandCenter = center;
        gameplayCamera = camera;
    }

    public override void InstallBindings()
    {
        if (resourceDelivery == null || commandController == null || playerController == null ||
            missionController == null || mobileControls == null || commandCenter == null || gameplayCamera == null)
            throw new ZenjectException("Northern Post: missing reference in scene installer.");

        Container.BindInstance(resourceDelivery);
        Container.BindInstance(commandController);
        Container.BindInstance(playerController);
        Container.BindInstance(missionController);
        Container.BindInstance(mobileControls);
        Container.BindInstance(commandCenter);
        Container.BindInstance(gameplayCamera);
    }
}

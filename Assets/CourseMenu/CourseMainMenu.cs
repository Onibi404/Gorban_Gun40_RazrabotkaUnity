using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.InputSystem;

/// <summary>
/// Minimal single-mission menu for the custom Frostfall "Northern Post" project.
/// This intentionally does not interact with the original MainMenu or GameManager.
/// Scene 'Game_Simple' must be included in Build Profiles > Scene List.
/// </summary>
public sealed class CourseMainMenu : MonoBehaviour
{
    [Header("Buttons created by the menu builder")]
    public Button playButton;
    public Button controlsButton;
    public Button exitButton;
    public Button closeControlsButton;
    public GameObject controlsOverlay;

    private void Awake()
    {
        // If the player returned from the mission result screen, the game may be paused.
        Time.timeScale = 1f;
        if (controlsOverlay != null) controlsOverlay.SetActive(false);
    }

    private void OnEnable()
    {
        if (playButton != null) playButton.onClick.AddListener(Play);
        if (controlsButton != null) controlsButton.onClick.AddListener(OpenControls);
        if (exitButton != null) exitButton.onClick.AddListener(Exit);
        if (closeControlsButton != null) closeControlsButton.onClick.AddListener(CloseControls);
    }

    private void OnDisable()
    {
        if (playButton != null) playButton.onClick.RemoveListener(Play);
        if (controlsButton != null) controlsButton.onClick.RemoveListener(OpenControls);
        if (exitButton != null) exitButton.onClick.RemoveListener(Exit);
        if (closeControlsButton != null) closeControlsButton.onClick.RemoveListener(CloseControls);
    }

    private void Update()
    {
        if (controlsOverlay != null && controlsOverlay.activeSelf &&
            Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            CloseControls();
        }
    }

    private void Play()
    {
        if (!Application.CanStreamedLevelBeLoaded("Game_Simple"))
        {
            Debug.LogError("[NorthernPost] Game_Simple is not included in Build Profiles > Scene List.", this);
            return;
        }
        Time.timeScale = 1f;
        SceneManager.LoadScene("Game_Simple");
    }

    private void OpenControls()
    {
        if (controlsOverlay != null) controlsOverlay.SetActive(true);
    }

    private void CloseControls()
    {
        if (controlsOverlay != null) controlsOverlay.SetActive(false);
    }

    private void Exit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}

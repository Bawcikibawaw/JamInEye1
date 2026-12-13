using UnityEngine;
using System.Collections;
using UnityEngine.SceneManagement;
using DG.Tweening;

public class LevelTrigger : MonoBehaviour
{
    public string nextSceneName;
    public float fadeDuration = 0.5f;
    public bool isFinalLevel = false;
    public string victorySceneName = "Final";

    private bool _triggered = false;

    void OnTriggerEnter2D(Collider2D other)
    {
        if (_triggered || other.GetComponent<SlimeThrower>() == null) return;
        _triggered = true;
        StartCoroutine(TransitionRoutine());
    }

    IEnumerator TransitionRoutine()
    {
        // 1. Fade to black
        if (FadeManager.Instance != null)
            yield return FadeManager.Instance.FadeOut(fadeDuration).WaitForCompletion();

        // 2. Victory Check
        if (isFinalLevel)
        {
            if (GameTimer.Instance != null) GameTimer.Instance.StopTimer();

            MainAudioManager.Instance?.Play("LevelChangeSFX");

            LoadOrActivateScene(victorySceneName);
            yield break;
        }

        // 3. Load or activate preloaded next scene
        MainAudioManager.Instance?.Play("LevelChangeSFX");
        LoadOrActivateScene(nextSceneName);
    }

    private void LoadOrActivateScene(string targetScene)
    {
        LevelPreloader preloader = FindFirstObjectByType<LevelPreloader>();
        if (preloader != null && preloader.nextSceneName == targetScene && preloader.AsyncOperation != null)
        {
            preloader.AsyncOperation.allowSceneActivation = true;
            return;
        }

        SceneManager.LoadScene(targetScene);
    }
}

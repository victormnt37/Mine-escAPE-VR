using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

public class GestorEscenas : MonoBehaviour
{
    [Header("Fade to Black (VR)")]
    [SerializeField] private float duracionFade = 0.8f;
    [SerializeField] private CanvasGroup fadeCanvasGroup;

    private bool _cambiandoEscena;

    public void LoadScene(string sceneName)
    {
        if (_cambiandoEscena) return;
        StartCoroutine(CargarConFade(sceneName));
    }

    private IEnumerator CargarConFade(string sceneName)
    {
        _cambiandoEscena = true;
        Time.timeScale = 1f;

        if (fadeCanvasGroup != null && duracionFade > 0f)
        {
            fadeCanvasGroup.gameObject.SetActive(true);
            float t = 0f;
            float alphaInicial = fadeCanvasGroup.alpha;

            while (t < duracionFade)
            {
                t += Time.unscaledDeltaTime;
                fadeCanvasGroup.alpha = Mathf.Lerp(alphaInicial, 1f, t / duracionFade);
                yield return null;
            }

            fadeCanvasGroup.alpha = 1f;
        }

        SceneManager.LoadScene(sceneName);
    }

    public void Exit()
    {
        Application.Quit();
        UnityEditor.EditorApplication.isPlaying = false; // Solo en Unity Editor
    }
}
using System;
using System.Collections;
using TMPro;
using UnityEngine;

public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }
    public bool IsGameplayActive { get; private set; }
    public event Action OnMinigameStarted;
    public event Action OnPlayerDefeated;

    [Header("UI Cuenta Atrás")]
    [SerializeField] private GameObject countdownPanel;
    [SerializeField] private TMP_Text countdownText;
    [SerializeField] private float stepDuration = 1f;
    [SerializeField] private float goDisplayDuration = 0.5f;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void Start()
    {
        IsGameplayActive = false;
        StartCoroutine(CountdownRoutine());
    }

    private IEnumerator CountdownRoutine()
    {
        if (countdownPanel != null)
            countdownPanel.SetActive(true);

        for (int i = 3; i >= 1; i--)
        {
            if (countdownText != null)
                countdownText.text = i.ToString();
            
            yield return new WaitForSeconds(stepDuration);
        }

        if (countdownText != null)
            countdownText.text = "GO!";

        yield return new WaitForSeconds(goDisplayDuration);

        if (countdownPanel != null)
            countdownPanel.SetActive(false);

        IsGameplayActive = true;
        OnMinigameStarted?.Invoke();
    }
}
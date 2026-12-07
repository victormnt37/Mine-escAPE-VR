using UnityEngine;
using TMPro;

public class PlayerTimeRecord : MonoBehaviour
{
    private float CurrentTime;
    private float BestTime;
    private bool isTimeRunning = false;

    [SerializeField] private TMP_Text TimerText;

    #region Eventos
    private void Start()
    {
        if (GameManager.Instance != null)
        {
            GameManager.Instance.OnMinigameStarted += StartTimer;
            GameManager.Instance.OnPlayerDefeated += StopTimer;
        }
    }

    private void OnDisable()
    {
        if (GameManager.Instance != null)
        {
            GameManager.Instance.OnMinigameStarted -= StartTimer;
            GameManager.Instance.OnPlayerDefeated -= StopTimer;
        }
    }
    #endregion

    public void Update()
    {
        UpdateCurrentTime();
    }

    private void StartTimer()
    {
        CurrentTime = 0f;
        isTimeRunning = true;
    }
    
    private void StopTimer() { isTimeRunning = false; }

    private void UpdateCurrentTime()
    {
        if (isTimeRunning)
        {
            CurrentTime += Time.deltaTime;
            UpdateUITimer(CurrentTime);
        }

    }

    private void UpdateUITimer(float newTime)
    {
        if (TimerText == null)
            return;

        float clampedTime = Mathf.Max(0f, newTime);
        int totalCentiseconds = Mathf.FloorToInt(clampedTime * 100f);

        int minutes = totalCentiseconds / 6000;
        int seconds = (totalCentiseconds / 100) % 60;
        int centiseconds = totalCentiseconds % 100;

        TimerText.text = $"{minutes:00}:{seconds:00}:{centiseconds:00}";
    }
}

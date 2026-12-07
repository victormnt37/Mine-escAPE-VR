using System;
using TMPro;
using UnityEngine;

public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }
    public GameState CurrentGameState { get; private set; }

    //Eventos
    public event Action OnMinigameStarted; //Se dispara al subirse el jugador en la vagoneta
    public event Action OnPlayerDefeated; //Se dispara si el jugador se choca contra un obstáculo
    public event Action OnPlayerPowerUp; //Se dispara si el jugador recolecta un plátano


    private PlayerCollisionDetection currentPlayer;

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
        CurrentGameState = GameState.Intermission;
    }

    #region Player Registration
    public void RegisterPlayer(PlayerCollisionDetection player)
    {
        //Registrar al jugador para poder escuchar sus eventos
    }

    public void UnregisterPlayer(PlayerCollisionDetection player)
    {
        //Desregistrar al jugador para dejar de escuchar a sus eventos y así ahorrar memoria
    }
    #endregion
}

public enum GameState
{
    Intermission, //Menu principal, todo quieto
    Preparacion, //El jugador ha roto la piedra, pero no se ha subido a la vagoneta
    Juego //El jugador se ha subido a la vagoneta y empieza moverse
}
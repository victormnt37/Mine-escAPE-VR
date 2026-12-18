using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

namespace MineEscape
{
    /// <summary>
    /// Controla el cambio de carril discreto de la vagoneta (3 raíles paralelos: 0 = Izquierdo, 1 = Central, 2 = Derecho).
    /// Mueve suavemente el contenedor padre (vagoneta + XR Origin) solo en el eje X local para evitar mareos en VR.
    /// </summary>
    public class VagonetaCarriles : MonoBehaviour
    {
        public const int CarrilIzquierdo = 0;
        public const int CarrilCentral = 1;
        public const int CarrilDerecho = 2;

        [Header("Configuración de carriles")]
        [Tooltip("Carril inicial al empezar (0 = Izquierdo, 1 = Central, 2 = Derecho).")]
        [SerializeField, Range(0, 2)] private int carrilInicial = CarrilCentral;

        [Tooltip("Separación horizontal (en metros) entre carriles contiguos si no se usan puntosCarriles.")]
        [SerializeField] private float distanciaEntreCarriles = 2.0f;

        [Tooltip("Opcional: si asignas exactamente 3 Transforms (Izq, Centro, Der), se usará su posición X local en lugar de distanciaEntreCarriles.")]
        [SerializeField] private Transform[] puntosCarriles;

        [Header("Transición (sin salto vertical para confort VR)")]
        [Tooltip("Duración del desplazamiento lateral entre carriles en segundos.")]
        [SerializeField, Min(0.01f)] private float duracionCambio = 0.16f;

        [Tooltip("Tiempo mínimo entre dos cambios de carril consecutivos.")]
        [SerializeField, Min(0f)] private float cooldownCambio = 0.15f;

        [Tooltip("Curva de suavizado del movimiento lateral (0 a 1).")]
        [SerializeField] private AnimationCurve curvaTransicion = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [Header("Inclinación visual opcional (solo modelo, nunca la cámara VR)")]
        [Tooltip("Opcional: Transform del modelo 3D de la vagoneta para añadir un ligero balanceo lateral. NO asignes el XR Origin.")]
        [SerializeField] private Transform modeloVisualVagoneta;

        [Tooltip("Ángulo máximo en grados que se inclina el modelo visual al cambiar de carril.")]
        [SerializeField, Range(0f, 15f)] private float anguloInclinacionVisual = 6f;

        [Header("Integración con GameManager")]
        [Tooltip("Si está activo, solo permite cambiar de carril cuando GameManager está en GameState.Juego.")]
        [SerializeField] private bool soloEnEstadoJuego = true;

        [Header("Locomoción XR automática")]
        [Tooltip("Desactiva automáticamente Move/Turn/Teleportation/Climb/Grab Move durante la carrera (en Gameplay, al entrar desde MenuPrincipal, los apaga al instante si no hay GameManager o al entrar en GameState.Juego).")]
        [SerializeField] private bool desactivarLocomocionEnJuego = true;

        [Tooltip("Opcional: arrastra aquí los objetos de locomoción del XR Origin. Si se deja vacío, se buscan automáticamente entre los hijos.")]
        [SerializeField] private GameObject[] objetosLocomocionXR;

        [Header("Audio")]
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip sonidoCambioCarril;
        [SerializeField] private AudioClip sonidoTopeCarril;
        [SerializeField, Range(0f, 1f)] private float volumenSonido = 0.85f;

        [Header("Debug en Editor (Teclado)")]
        [Tooltip("Permite probar el cambio de carril con A/D o Flechas Izquierda/Derecha sin gafas.")]
        [SerializeField] private bool permitirTecladoDebug = true;

        [Header("Eventos")]
        [Tooltip("Se invoca al iniciar un cambio de carril válido (pasa el nuevo índice 0, 1 o 2).")]
        public UnityEvent<int> alCambiarCarril;

        public event Action<int> OnCarrilCambiado;

        public int CarrilActual { get; private set; }
        /// <summary>Valor suavizado entre 0 (Izquierdo), 1 (Central) y 2 (Derecho) durante la transición.</summary>
        public float CarrilInterpolado { get; private set; }
        public bool EstaCambiando => _enTransicion;
        /// <summary>Si es true (activado por MovimientoVagonetaVR en raíles curvos), este script no mueve transform.position directamente.</summary>
        public bool PosicionControladaExternamente { get; set; }

        private static readonly string[] NombresLocomocionDefecto =
        {
            "Move",
            "Turn",
            "Teleportation",
            "Climb",
            "Grab Move"
        };

        private float _offsetLateralActual;
        private float _offsetInicioTransicion;
        private float _offsetObjetivoTransicion;
        private float _carrilInicioTransicion;
        private float _tiempoTransicion;
        private float _ultimoCambioTime = -999f;
        private int _direccionVisual;
        private bool _enTransicion;
        private Quaternion _rotacionBaseModelo = Quaternion.identity;
        private bool _locomocionDesactivadaPorJuego;
        private GameState? _ultimoEstadoObservado;

        private void Awake()
        {
            CarrilActual = Mathf.Clamp(carrilInicial, CarrilIzquierdo, CarrilDerecho);
            CarrilInterpolado = CarrilActual;

            if (modeloVisualVagoneta != null)
            {
                _rotacionBaseModelo = modeloVisualVagoneta.localRotation;
            }

            InicializarListaLocomocionSiVacia();
            _offsetLateralActual = ObtenerOffsetLateralDeCarril(CarrilActual);
        }

        private void OnEnable()
        {
            if (GameManager.Instance != null)
            {
                GameManager.Instance.OnMinigameStarted += AlEmpezarMinijuego;
                GameManager.Instance.OnPlayerDefeated += AlPerderMinijuego;
            }
        }

        private void Start()
        {
            if (GameManager.Instance != null)
            {
                GameManager.Instance.OnMinigameStarted -= AlEmpezarMinijuego;
                GameManager.Instance.OnMinigameStarted += AlEmpezarMinijuego;
                GameManager.Instance.OnPlayerDefeated -= AlPerderMinijuego;
                GameManager.Instance.OnPlayerDefeated += AlPerderMinijuego;
                SincronizarLocomocionConEstado(GameManager.Instance.CurrentGameState, forzar: true);
            }
            else if (desactivarLocomocionEnJuego)
            {
                // En Gameplay se entra directo desde MenuPrincipal ya subido en la vagoneta.
                SetLocomocionXRActiva(false);
            }
        }

        private void OnDisable()
        {
            if (GameManager.Instance != null)
            {
                GameManager.Instance.OnMinigameStarted -= AlEmpezarMinijuego;
                GameManager.Instance.OnPlayerDefeated -= AlPerderMinijuego;
            }
        }

        private void Update()
        {
            if (GameManager.Instance != null)
            {
                SincronizarLocomocionConEstado(GameManager.Instance.CurrentGameState, forzar: false);
            }

            ActualizarDebugTeclado();
            ActualizarTransicion();
        }

        /// <summary>
        /// Intenta mover la vagoneta un carril a la izquierda.
        /// </summary>
        public bool MoverIzquierda() => IntentarCambiarCarril(-1);

        /// <summary>
        /// Intenta mover la vagoneta un carril a la derecha.
        /// </summary>
        public bool MoverDerecha() => IntentarCambiarCarril(1);

        /// <summary>
        /// Intenta cambiar de carril en la dirección indicada (-1 izquierda, +1 derecha).
        /// Devuelve true si el cambio se inició, false si estaba bloqueado o en el límite lateral.
        /// </summary>
        public bool IntentarCambiarCarril(int direccion)
        {
            if (direccion == 0) return false;
            if (!PuedeCambiarAhora()) return false;

            int paso = direccion < 0 ? -1 : 1;
            int nuevoCarril = Mathf.Clamp(CarrilActual + paso, CarrilIzquierdo, CarrilDerecho);

            if (nuevoCarril == CarrilActual)
            {
                ReproducirSonido(sonidoTopeCarril);
                return false;
            }

            CarrilActual = nuevoCarril;
            _ultimoCambioTime = Time.time;

            _carrilInicioTransicion = CarrilInterpolado;
            _offsetInicioTransicion = _offsetLateralActual;
            _offsetObjetivoTransicion = ObtenerOffsetLateralDeCarril(CarrilActual);
            _tiempoTransicion = 0f;
            _direccionVisual = paso;
            _enTransicion = true;

            ReproducirSonido(sonidoCambioCarril);
            OnCarrilCambiado?.Invoke(CarrilActual);
            alCambiarCarril?.Invoke(CarrilActual);

            return true;
        }

        /// <summary>
        /// Reposiciona la vagoneta al instante en el carril central (útil al reiniciar partida).
        /// </summary>
        public void ReiniciarAlCentro()
        {
            _enTransicion = false;
            _ultimoCambioTime = -999f;
            CarrilActual = CarrilCentral;
            CarrilInterpolado = CarrilCentral;
            AplicarOffsetLateral(ObtenerOffsetLateralDeCarril(CarrilActual));

            if (modeloVisualVagoneta != null)
            {
                modeloVisualVagoneta.localRotation = _rotacionBaseModelo;
            }
        }

        public bool PuedeCambiarAhora()
        {
            if (Time.time - _ultimoCambioTime < cooldownCambio)
                return false;

            if (soloEnEstadoJuego && GameManager.Instance != null)
            {
                return GameManager.Instance.CurrentGameState == GameState.Juego;
            }

            return true;
        }

        private void ActualizarTransicion()
        {
            if (!_enTransicion) return;

            _tiempoTransicion += Time.deltaTime;
            float tLineal = Mathf.Clamp01(_tiempoTransicion / duracionCambio);
            float tCurva = curvaTransicion != null ? curvaTransicion.Evaluate(tLineal) : Mathf.SmoothStep(0f, 1f, tLineal);

            CarrilInterpolado = Mathf.LerpUnclamped(_carrilInicioTransicion, CarrilActual, tCurva);
            float nuevoOffset = Mathf.LerpUnclamped(_offsetInicioTransicion, _offsetObjetivoTransicion, tCurva);
            AplicarOffsetLateral(nuevoOffset);

            if (modeloVisualVagoneta != null && anguloInclinacionVisual > 0f)
            {
                // Inclinación suave que llega al pico a mitad del desplazamiento y vuelve a 0 al terminar.
                float factorSeno = Mathf.Sin(tLineal * Mathf.PI);
                float roll = -_direccionVisual * anguloInclinacionVisual * factorSeno;
                modeloVisualVagoneta.localRotation = _rotacionBaseModelo * Quaternion.Euler(0f, 0f, roll);
            }

            if (tLineal >= 1f)
            {
                _enTransicion = false;
                CarrilInterpolado = CarrilActual;
                AplicarOffsetLateral(_offsetObjetivoTransicion);

                if (modeloVisualVagoneta != null)
                {
                    modeloVisualVagoneta.localRotation = _rotacionBaseModelo;
                }
            }
        }

        private void ActualizarDebugTeclado()
        {
            if (!permitirTecladoDebug) return;

            Keyboard teclado = Keyboard.current;
            if (teclado == null) return;

            if (teclado.aKey.wasPressedThisFrame || teclado.leftArrowKey.wasPressedThisFrame)
            {
                MoverIzquierda();
            }
            else if (teclado.dKey.wasPressedThisFrame || teclado.rightArrowKey.wasPressedThisFrame)
            {
                MoverDerecha();
            }
        }

        private void AplicarOffsetLateral(float nuevoOffset)
        {
            float deltaLateral = nuevoOffset - _offsetLateralActual;
            if (!PosicionControladaExternamente && Mathf.Abs(deltaLateral) > 0.00001f)
            {
                // Desplaza perpendicularmente a la dirección de la vagoneta para no interferir con el avance frontal.
                transform.position += transform.right * deltaLateral;
            }
            _offsetLateralActual = nuevoOffset;
        }

        private float ObtenerOffsetLateralDeCarril(int carril)
        {
            if (puntosCarriles != null && puntosCarriles.Length == 3 &&
                puntosCarriles[carril] != null && puntosCarriles[CarrilCentral] != null)
            {
                Vector3 dif = puntosCarriles[carril].position - puntosCarriles[CarrilCentral].position;
                return Vector3.Dot(dif, transform.right);
            }

            // Carril 0 -> -distancia, Carril 1 -> 0, Carril 2 -> +distancia
            return (carril - CarrilCentral) * distanciaEntreCarriles;
        }

        /// <summary>
        /// Activa o desactiva manualmente los objetos de locomoción libre del XR Origin (Move, Turn, Teleportation, etc.).
        /// </summary>
        public void SetLocomocionXRActiva(bool activa)
        {
            if (objetosLocomocionXR == null) return;

            for (int i = 0; i < objetosLocomocionXR.Length; i++)
            {
                if (objetosLocomocionXR[i] != null && objetosLocomocionXR[i].activeSelf != activa)
                {
                    objetosLocomocionXR[i].SetActive(activa);
                }
            }

            _locomocionDesactivadaPorJuego = !activa;
        }

        private void InicializarListaLocomocionSiVacia()
        {
            if (objetosLocomocionXR != null && objetosLocomocionXR.Length > 0)
                return;

            List<GameObject> encontrados = new List<GameObject>();
            Transform[] hijos = GetComponentsInChildren<Transform>(true);

            foreach (Transform t in hijos)
            {
                for (int i = 0; i < NombresLocomocionDefecto.Length; i++)
                {
                    if (t.name == NombresLocomocionDefecto[i])
                    {
                        encontrados.Add(t.gameObject);
                        break;
                    }
                }
            }

            objetosLocomocionXR = encontrados.ToArray();
        }

        private void AlEmpezarMinijuego()
        {
            if (desactivarLocomocionEnJuego)
                SetLocomocionXRActiva(false);
        }

        private void AlPerderMinijuego()
        {
            if (desactivarLocomocionEnJuego && _locomocionDesactivadaPorJuego)
                SetLocomocionXRActiva(true);
        }

        private void SincronizarLocomocionConEstado(GameState estadoActual, bool forzar)
        {
            if (!desactivarLocomocionEnJuego) return;
            if (!forzar && _ultimoEstadoObservado.HasValue && _ultimoEstadoObservado.Value == estadoActual)
                return;

            _ultimoEstadoObservado = estadoActual;

            if (estadoActual == GameState.Juego)
            {
                SetLocomocionXRActiva(false);
            }
            else if (_locomocionDesactivadaPorJuego || forzar)
            {
                // En Intermission y Preparacion se mantiene activa para poder moverse y picar las rocas.
                SetLocomocionXRActiva(true);
            }
        }

        private void ReproducirSonido(AudioClip clip)
        {
            if (clip == null) return;

            if (audioSource != null)
            {
                audioSource.PlayOneShot(clip, volumenSonido);
            }
            else
            {
                AudioSource.PlayClipAtPoint(clip, transform.position, volumenSonido);
            }
        }
    }
}

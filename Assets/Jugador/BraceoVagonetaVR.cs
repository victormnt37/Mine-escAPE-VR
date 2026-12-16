using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.Gestures;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace MineEscape
{
    /// <summary>
    /// Controla la aceleración de la vagoneta por braceo ALTERNO (izquierdo -> derecho -> izquierdo...).
    /// Al obligar a alternar, siempre queda un brazo delante de las cámaras de las gafas (evitando perder tracking sin mandos).
    /// - Modo Mandos: mantener Grip (Select) pulsado + mover el brazo de delante hacia atrás.
    /// - Modo Sin Mandos (Hand Tracking): mano en puño/agarre + mover el brazo de delante hacia atrás.
    /// </summary>
    public class BraceoVagonetaVR : MonoBehaviour
    {
        public enum BrazoActivo
        {
            Ninguno,
            Izquierdo,
            Derecho
        }

        [Header("Referencia compartida")]
        [Tooltip("Reutiliza las referencias de mandos, manos, XRHandTrackingEvents y zona alta de EntradaCambioCarrilVR.")]
        [SerializeField] private EntradaCambioCarrilVR entradaCambioCarril;

        [Header("Modo Mandos (Grip pulsado)")]
        [Tooltip("Asigna 'XRI Left Interaction/Select' (Grip izquierdo).")]
        [SerializeField] private InputActionProperty gripIzquierdo;

        [Tooltip("Asigna 'XRI Right Interaction/Select' (Grip derecho).")]
        [SerializeField] private InputActionProperty gripDerecho;

        [Header("Modo Sin Mandos (Hand Tracking - Puño cerrado)")]
        [Tooltip("Asset XRHandShape de puño cerrado ('Fist Hand Shape' del sample Gestures).")]
        [SerializeField] private XRHandShape formaPuno;

        [Tooltip("Opcional: segunda forma válida más permisiva ('Grab Hand Shape') para que no falle si no aprietas del todo el pulgar.")]
        [SerializeField] private XRHandShape formaAgarreAlternativa;

        [Header("Detección del braceo alterno")]
        [Tooltip("Si está activo, exige alternar brazo izquierdo y derecho (izquierdo -> derecho -> izquierdo...).")]
        [SerializeField] private bool exigirAlternancia = true;

        [Tooltip("Recorrido mínimo hacia atrás (en metros) para validar una brazada. Un valor corto (~0.18m) evita sacar la mano de las cámaras.")]
        [SerializeField, Min(0.05f)] private float distanciaMinimaBrazada = 0.18f;

        [Tooltip("Velocidad mínima hacia atrás (m/s) para que el movimiento cuente como brazada y no como reposo.")]
        [SerializeField, Min(0.05f)] private float velocidadMinimaBrazada = 0.40f;

        [Tooltip("Si pasan estos segundos sin ninguna brazada, se permite retomar con cualquiera de los dos brazos.")]
        [SerializeField, Min(0.1f)] private float tiempoResetAlternancia = 0.90f;

        [Tooltip("Tiempo mínimo entre dos brazadas consecutivas.")]
        [SerializeField, Min(0.05f)] private float cooldownEntreBrazadas = 0.14f;

        [Header("Física de velocidad (GDD)")]
        [SerializeField, Min(0f)] private float velocidadMinima = 0f;
        [SerializeField, Min(0.1f)] private float velocidadMaximaBase = 25f;
        [SerializeField, Min(0.1f)] private float impulsoPorBrazada = 5.5f;
        [Tooltip("Bonus proporcional a la rapidez de la brazada.")]
        [SerializeField, Min(0f)] private float multiplicadorFuerzaBrazada = 1.2f;
        [Tooltip("Velocidad que se pierde por segundo al dejar de bracear (fricción).")]
        [SerializeField, Min(0f)] private float friccionPorSegundo = 4.5f;

        [Header("Integración con GameManager")]
        [Tooltip("Si está activo, solo acepta braceo cuando GameManager está en GameState.Juego.")]
        [SerializeField] private bool soloEnEstadoJuego = true;

        [Header("Háptica y Audio (opcional)")]
        [SerializeField, Range(0f, 1f)] private float amplitudHapticaBrazada = 0.25f;
        [SerializeField, Min(0f)] private float duracionHapticaBrazada = 0.05f;
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip sonidoBrazada;
        [SerializeField, Range(0f, 1f)] private float volumenSonido = 0.7f;

        [Header("Debug en Editor (Teclado)")]
        [Tooltip("Pulsa W o Espacio en el editor para simular brazadas alternas sin gafas.")]
        [SerializeField] private bool permitirTecladoDebug = true;

        [Header("Eventos")]
        [Tooltip("Se invoca cada vez que se valida una brazada alterna (pasa la velocidad actual).")]
        public UnityEvent<float> alDarBrazada;

        public event Action<BrazoActivo, float> OnBrazadaValida;

        public float VelocidadActual { get; private set; }
        public float VelocidadMaximaActual => velocidadMaximaBase + _extraVelocidadTurbo;
        public float VelocidadNormalizada => VelocidadMaximaActual > 0f
            ? Mathf.Clamp01((VelocidadActual - velocidadMinima) / Mathf.Max(0.01f, VelocidadMaximaActual - velocidadMinima))
            : 0f;

        /// <summary>
        /// Último brazo que dio un impulso. El siguiente brazo esperado será el contrario.
        /// </summary>
        public BrazoActivo UltimoBrazoQueImpulso { get; private set; } = BrazoActivo.Ninguno;
        public BrazoActivo SiguienteBrazoEsperado =>
            UltimoBrazoQueImpulso == BrazoActivo.Izquierdo ? BrazoActivo.Derecho :
            UltimoBrazoQueImpulso == BrazoActivo.Derecho ? BrazoActivo.Izquierdo :
            BrazoActivo.Ninguno;

        public bool PunoIzquierdoDetectado { get; private set; }
        public bool PunoDerechoDetectado { get; private set; }

        private struct EstadoBrazo
        {
            public bool PosicionPreviaValida;
            public float UltimaZLocal;
            public float RecorridoAtrasAcumulado;
            public bool EsperandoAdelantar;
        }

        private EstadoBrazo _estadoIzquierdo;
        private EstadoBrazo _estadoDerecho;

        private bool _poseManoIzqValida;
        private bool _poseManoDerValida;
        private Vector3 _posWorldManoIzq;
        private Vector3 _posWorldManoDer;

        private float _ultimaBrazadaTime = -999f;
        private float _extraVelocidadTurbo;
        private float _finTurboTime;

        private void Awake()
        {
            if (entradaCambioCarril == null)
                entradaCambioCarril = GetComponent<EntradaCambioCarrilVR>();

            VelocidadActual = velocidadMinima;
        }

        private void OnEnable()
        {
            HabilitarSiNecesario(gripIzquierdo);
            HabilitarSiNecesario(gripDerecho);

            if (entradaCambioCarril != null)
            {
                if (entradaCambioCarril.EventosManoIzquierda != null)
                    entradaCambioCarril.EventosManoIzquierda.jointsUpdated.AddListener(OnJointsIzquierda);

                if (entradaCambioCarril.EventosManoDerecha != null)
                    entradaCambioCarril.EventosManoDerecha.jointsUpdated.AddListener(OnJointsDerecha);
            }
        }

        private void OnDisable()
        {
            DeshabilitarSiDirecta(gripIzquierdo);
            DeshabilitarSiDirecta(gripDerecho);

            if (entradaCambioCarril != null)
            {
                if (entradaCambioCarril.EventosManoIzquierda != null)
                    entradaCambioCarril.EventosManoIzquierda.jointsUpdated.RemoveListener(OnJointsIzquierda);

                if (entradaCambioCarril.EventosManoDerecha != null)
                    entradaCambioCarril.EventosManoDerecha.jointsUpdated.RemoveListener(OnJointsDerecha);
            }
        }

        private void Update()
        {
            ActualizarTurbo();

            if (!PuedeBracearAhora())
            {
                ReiniciarSeguimientoBrazos();
                return;
            }

            // Si pasa demasiado tiempo sin bracear, permite retomar con cualquier brazo para no atascar al jugador.
            if (UltimoBrazoQueImpulso != BrazoActivo.Ninguno &&
                Time.time - _ultimaBrazadaTime > tiempoResetAlternancia)
            {
                UltimoBrazoQueImpulso = BrazoActivo.Ninguno;
            }

            ActualizarDebugTeclado();

            bool usandoManos = entradaCambioCarril != null && entradaCambioCarril.EstaEnModoManos();

            ProcesarBrazo(BrazoActivo.Izquierdo, usandoManos, ref _estadoIzquierdo);
            ProcesarBrazo(BrazoActivo.Derecho, usandoManos, ref _estadoDerecho);

            // Fricción continua (GDD 4.3)
            if (VelocidadActual > velocidadMinima)
            {
                VelocidadActual = Mathf.Max(velocidadMinima, VelocidadActual - friccionPorSegundo * Time.deltaTime);
            }
        }

        /// <summary>
        /// Aplica un impulso y sube el límite máximo temporalmente (ej. al recoger un plátano).
        /// </summary>
        public void AplicarTurboPlatano(float impulsoInmediato, float extraVelocidadMaxima, float duracionSegundos)
        {
            _extraVelocidadTurbo = Mathf.Max(_extraVelocidadTurbo, extraVelocidadMaxima);
            _finTurboTime = Mathf.Max(_finTurboTime, Time.time + duracionSegundos);
            VelocidadActual = Mathf.Min(VelocidadMaximaActual, VelocidadActual + impulsoInmediato);
        }

        /// <summary>
        /// Detiene la vagoneta y limpia el estado de braceo (útil al reiniciar partida o chocar).
        /// </summary>
        public void ReiniciarVelocidad()
        {
            VelocidadActual = velocidadMinima;
            _extraVelocidadTurbo = 0f;
            _finTurboTime = 0f;
            UltimoBrazoQueImpulso = BrazoActivo.Ninguno;
            ReiniciarSeguimientoBrazos();
        }

        private bool PuedeBracearAhora()
        {
            if (soloEnEstadoJuego && GameManager.Instance != null)
            {
                return GameManager.Instance.CurrentGameState == GameState.Juego;
            }
            return true;
        }

        private void ProcesarBrazo(BrazoActivo brazo, bool usandoManos, ref EstadoBrazo estado)
        {
            bool esIzquierdo = brazo == BrazoActivo.Izquierdo;

            // Si este brazo está arriba cambiando de carril, pausamos su seguimiento de braceo.
            if (entradaCambioCarril != null)
            {
                bool permitido = esIzquierdo
                    ? entradaCambioCarril.PuedeBracearIzquierda
                    : entradaCambioCarril.PuedeBracearDerecha;

                if (!permitido)
                {
                    estado.PosicionPreviaValida = false;
                    estado.RecorridoAtrasAcumulado = 0f;
                    return;
                }
            }

            if (!IntentarObtenerZLocalMano(esIzquierdo, usandoManos, out float zLocalActual))
            {
                estado.PosicionPreviaValida = false;
                estado.RecorridoAtrasAcumulado = 0f;
                return;
            }

            if (!estado.PosicionPreviaValida)
            {
                estado.UltimaZLocal = zLocalActual;
                estado.PosicionPreviaValida = true;
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            float deltaZ = zLocalActual - estado.UltimaZLocal;
            estado.UltimaZLocal = zLocalActual;

            // Si la mano se mueve hacia adelante, se prepara para la siguiente brazada hacia atrás.
            if (deltaZ > 0.005f)
            {
                estado.RecorridoAtrasAcumulado = 0f;
                estado.EsperandoAdelantar = false;
                return;
            }

            bool agarreActivo = TieneAgarreActivo(esIzquierdo, usandoManos);
            if (!agarreActivo)
            {
                estado.RecorridoAtrasAcumulado = 0f;
                return;
            }

            if (estado.EsperandoAdelantar)
                return;

            // deltaZ negativo = la mano se mueve de delante hacia atrás en el eje de la vagoneta.
            float retroceso = -deltaZ;
            float velocidadAtras = retroceso / dt;

            if (velocidadAtras >= velocidadMinimaBrazada)
            {
                estado.RecorridoAtrasAcumulado += retroceso;
            }
            else
            {
                // Decae poco a poco si se frena a mitad del recorrido.
                estado.RecorridoAtrasAcumulado = Mathf.Max(0f, estado.RecorridoAtrasAcumulado - dt * 0.35f);
            }

            if (estado.RecorridoAtrasAcumulado >= distanciaMinimaBrazada)
            {
                IntentarValidarBrazada(brazo, velocidadAtras, usandoManos, ref estado);
            }
        }

        private void IntentarValidarBrazada(BrazoActivo brazo, float velocidadAtras, bool usandoManos, ref EstadoBrazo estado)
        {
            if (Time.time - _ultimaBrazadaTime < cooldownEntreBrazadas)
                return;

            // Regla de alternancia: si este mismo brazo dio la última brazada, debe empujar el otro primero.
            if (exigirAlternancia && UltimoBrazoQueImpulso == brazo)
                return;

            estado.RecorridoAtrasAcumulado = 0f;
            estado.EsperandoAdelantar = true;

            // Al validar este brazo, liberamos al brazo contrario para su próxima brazada.
            if (brazo == BrazoActivo.Izquierdo)
                _estadoDerecho.EsperandoAdelantar = false;
            else
                _estadoIzquierdo.EsperandoAdelantar = false;

            UltimoBrazoQueImpulso = brazo;
            _ultimaBrazadaTime = Time.time;

            float bonus = Mathf.Max(0f, velocidadAtras - velocidadMinimaBrazada) * multiplicadorFuerzaBrazada;
            float incremento = impulsoPorBrazada + bonus;
            VelocidadActual = Mathf.Clamp(VelocidadActual + incremento, velocidadMinima, VelocidadMaximaActual);

            if (!usandoManos && entradaCambioCarril != null)
            {
                HapticImpulsePlayer haptica = brazo == BrazoActivo.Izquierdo
                    ? entradaCambioCarril.HapticaIzquierda
                    : entradaCambioCarril.HapticaDerecha;

                if (haptica != null && amplitudHapticaBrazada > 0f && duracionHapticaBrazada > 0f)
                {
                    haptica.SendHapticImpulse(amplitudHapticaBrazada, duracionHapticaBrazada);
                }
            }

            if (sonidoBrazada != null)
            {
                if (audioSource != null)
                    audioSource.PlayOneShot(sonidoBrazada, volumenSonido);
                else
                    AudioSource.PlayClipAtPoint(sonidoBrazada, transform.position, volumenSonido);
            }

            OnBrazadaValida?.Invoke(brazo, VelocidadActual);
            alDarBrazada?.Invoke(VelocidadActual);
        }

        private bool TieneAgarreActivo(bool esIzquierdo, bool usandoManos)
        {
            if (usandoManos)
            {
                return esIzquierdo ? PunoIzquierdoDetectado : PunoDerechoDetectado;
            }

            InputAction accionGrip = esIzquierdo ? gripIzquierdo.action : gripDerecho.action;
            if (accionGrip == null) return false;

            return accionGrip.IsPressed();
        }

        private bool IntentarObtenerZLocalMano(bool esIzquierdo, bool usandoManos, out float zLocal)
        {
            if (entradaCambioCarril == null)
            {
                zLocal = 0f;
                return false;
            }

            Vector3 posWorld;
            if (usandoManos)
            {
                Transform tMano = esIzquierdo
                    ? entradaCambioCarril.ManoTrackingIzquierda
                    : entradaCambioCarril.ManoTrackingDerecha;

                if (tMano != null && tMano.gameObject.activeInHierarchy)
                {
                    posWorld = tMano.position;
                }
                else
                {
                    bool valida = esIzquierdo ? _poseManoIzqValida : _poseManoDerValida;
                    if (!valida)
                    {
                        zLocal = 0f;
                        return false;
                    }
                    posWorld = esIzquierdo ? _posWorldManoIzq : _posWorldManoDer;
                }
            }
            else
            {
                Transform mando = esIzquierdo
                    ? entradaCambioCarril.MandoIzquierdo
                    : entradaCambioCarril.MandoDerecho;

                if (mando == null || !mando.gameObject.activeInHierarchy)
                {
                    zLocal = 0f;
                    return false;
                }
                posWorld = mando.position;
            }

            // Medimos Z en el espacio local de la vagoneta (así girar la cabeza 360° no afecta al braceo).
            zLocal = transform.InverseTransformPoint(posWorld).z;
            return true;
        }

        private void OnJointsIzquierda(XRHandJointsUpdatedEventArgs args)
        {
            _poseManoIzqValida = args.hand.isTracked;
            if (!_poseManoIzqValida)
            {
                PunoIzquierdoDetectado = false;
                return;
            }

            _posWorldManoIzq = ConvertirPoseAMundo(args.hand.rootPose.position);
            PunoIzquierdoDetectado = EsPunoOAgarre(args);
        }

        private void OnJointsDerecha(XRHandJointsUpdatedEventArgs args)
        {
            _poseManoDerValida = args.hand.isTracked;
            if (!_poseManoDerValida)
            {
                PunoDerechoDetectado = false;
                return;
            }

            _posWorldManoDer = ConvertirPoseAMundo(args.hand.rootPose.position);
            PunoDerechoDetectado = EsPunoOAgarre(args);
        }

        private bool EsPunoOAgarre(XRHandJointsUpdatedEventArgs args)
        {
            bool esPuno = formaPuno != null && formaPuno.CheckConditions(args);
            bool esAgarre = formaAgarreAlternativa != null && formaAgarreAlternativa.CheckConditions(args);
            return esPuno || esAgarre;
        }

        private Vector3 ConvertirPoseAMundo(Vector3 posLocalTracking)
        {
            Transform origen = entradaCambioCarril != null ? entradaCambioCarril.OrigenTrackingXR : null;
            return origen != null ? origen.TransformPoint(posLocalTracking) : transform.TransformPoint(posLocalTracking);
        }

        private void ActualizarTurbo()
        {
            if (_extraVelocidadTurbo > 0f && Time.time >= _finTurboTime)
            {
                _extraVelocidadTurbo = 0f;
            }
        }

        private void ActualizarDebugTeclado()
        {
            if (!permitirTecladoDebug) return;

            Keyboard teclado = Keyboard.current;
            if (teclado == null) return;

            if (teclado.wKey.wasPressedThisFrame || teclado.spaceKey.wasPressedThisFrame)
            {
                BrazoActivo brazoSimulado = UltimoBrazoQueImpulso == BrazoActivo.Izquierdo
                    ? BrazoActivo.Derecho
                    : BrazoActivo.Izquierdo;

                if (brazoSimulado == BrazoActivo.Izquierdo)
                    IntentarValidarBrazada(brazoSimulado, velocidadMinimaBrazada + 0.5f, false, ref _estadoIzquierdo);
                else
                    IntentarValidarBrazada(brazoSimulado, velocidadMinimaBrazada + 0.5f, false, ref _estadoDerecho);
            }
        }

        private void ReiniciarSeguimientoBrazos()
        {
            _estadoIzquierdo = default;
            _estadoDerecho = default;
        }

        private static void HabilitarSiNecesario(InputActionProperty prop)
        {
            InputAction accion = prop.action;
            if (accion != null && !accion.enabled)
                accion.Enable();
        }

        private static void DeshabilitarSiDirecta(InputActionProperty prop)
        {
            InputAction accion = prop.action;
            if (accion != null && prop.reference == null)
                accion.Disable();
        }

#if UNITY_EDITOR
        private void Reset()
        {
            AutoConfigurarReferencias();
        }

        [ContextMenu("Auto-Configurar Referencias")]
        private void AutoConfigurarReferencias()
        {
            if (entradaCambioCarril == null)
                entradaCambioCarril = GetComponent<EntradaCambioCarrilVR>();

            InputActionReference gripIzqRef = BuscarInputActionReference("XRI Left Interaction", "Select");
            InputActionReference gripDerRef = BuscarInputActionReference("XRI Right Interaction", "Select");

            if (gripIzqRef != null) gripIzquierdo = new InputActionProperty(gripIzqRef);
            if (gripDerRef != null) gripDerecho = new InputActionProperty(gripDerRef);

            if (formaPuno == null)
                formaPuno = BuscarHandShape("Fist Hand Shape");

            if (formaAgarreAlternativa == null)
                formaAgarreAlternativa = BuscarHandShape("Grab Hand Shape");

            EditorUtility.SetDirty(this);
        }

        private static InputActionReference BuscarInputActionReference(string actionMapName, string actionName)
        {
            string[] guids = AssetDatabase.FindAssets("XRI Default Input Actions t:InputActionAsset");
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                UnityEngine.Object[] subAssets = AssetDatabase.LoadAllAssetsAtPath(path);
                foreach (UnityEngine.Object obj in subAssets)
                {
                    if (obj is InputActionReference actionRef &&
                        actionRef.action != null &&
                        actionRef.action.actionMap != null &&
                        actionRef.action.actionMap.name == actionMapName &&
                        actionRef.action.name == actionName)
                    {
                        return actionRef;
                    }
                }
            }
            return null;
        }

        private static XRHandShape BuscarHandShape(string nombre)
        {
            string[] guids = AssetDatabase.FindAssets($"{nombre} t:XRHandShape");
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                XRHandShape shape = AssetDatabase.LoadAssetAtPath<XRHandShape>(path);
                if (shape != null)
                    return shape;
            }
            return null;
        }
#endif
    }
}

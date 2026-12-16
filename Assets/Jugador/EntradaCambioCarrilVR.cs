using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.Gestures;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;

namespace MineEscape
{
    public enum ModoControlCarrilVR
    {
        Automatico,
        Mandos,
        Manos
    }

    /// <summary>
    /// Detecta el cambio de carril diferenciando entre Mandos y Hand Tracking:
    /// - Modo Mandos: subir un brazo a la zona alta + pulsar Trigger de esa mano (compatible con mantener Grip pulsado al bracear).
    /// - Modo Manos (Hand Tracking): subir un brazo a la zona alta + dejar la palma abierta (con XRHandShape directo, rearme e histéresis).
    /// </summary>
    public class EntradaCambioCarrilVR : MonoBehaviour
    {
        [Header("Referencias principales")]
        [SerializeField] private VagonetaCarriles vagonetaCarriles;

        [Tooltip("Main Camera dentro del XR Origin (se usa como referencia de altura relativa).")]
        [SerializeField] private Transform cabezaXR;

        [Tooltip("Camera Offset (o XR Origin) para convertir la posición de las manos de XR Hands al espacio del mundo.")]
        [SerializeField] private Transform origenTrackingXR;

        [Header("Modo de control")]
        [Tooltip("En Automatico detecta si usas mandos o Hand Tracking automáticamente.")]
        [SerializeField] private ModoControlCarrilVR modoControl = ModoControlCarrilVR.Automatico;

        [Header("Transforms de Mandos")]
        [Tooltip("Transform del mando izquierdo (Left Controller en XR Origin).")]
        [SerializeField] private Transform mandoIzquierdo;

        [Tooltip("Transform del mando derecho (Right Controller en XR Origin).")]
        [SerializeField] private Transform mandoDerecho;

        [Header("Transforms de Hand Tracking (opcional)")]
        [Tooltip("Opcional: Transform de la mano izquierda si existe en el XR Origin. Si está vacío, se usa la pose directa de XR Hands.")]
        [SerializeField] private Transform manoTrackingIzquierda;

        [Tooltip("Opcional: Transform de la mano derecha si existe en el XR Origin. Si está vacío, se usa la pose directa de XR Hands.")]
        [SerializeField] private Transform manoTrackingDerecha;

        [Header("Acciones de Mandos (XRI Default Input Actions)")]
        [Tooltip("Asigna 'XRI Left Interaction/Activate' (Trigger izquierdo). No hace falta soltar el Grip.")]
        [SerializeField] private InputActionProperty triggerIzquierdo;

        [Tooltip("Asigna 'XRI Right Interaction/Activate' (Trigger derecho). No hace falta soltar el Grip.")]
        [SerializeField] private InputActionProperty triggerDerecho;

        [Tooltip("Si está activo, en modo mandos hay que subir el brazo además de pulsar el Trigger.")]
        [SerializeField] private bool requerirBrazoArribaEnMandos = true;

        [Tooltip("Margen (en segundos) si aprietas el Trigger justo antes de terminar de subir el brazo.")]
        [SerializeField, Min(0f)] private float ventanaBufferTrigger = 0.20f;

        [Header("Zona de altura (relativa a la cabeza XR)")]
        [Tooltip("Altura mínima de la mano respecto a cabezaXR.y para entrar en zona alta. -0.25 = altura aproximada de hombros/pecho alto.")]
        [SerializeField] private float offsetAlturaActivacion = -0.25f;

        [Tooltip("Margen extra hacia abajo para salir de la zona alta y rearmar el gesto (evita parpadeos).")]
        [SerializeField, Min(0.01f)] private float histeresisBajada = 0.08f;

        [Header("Hand Tracking nativo (XR Hands - Palma abierta)")]
        [Tooltip("Componente XRHandTrackingEvents configurado con Handedness = Left.")]
        [SerializeField] private XRHandTrackingEvents eventosManoIzquierda;

        [Tooltip("Componente XRHandTrackingEvents configurado con Handedness = Right.")]
        [SerializeField] private XRHandTrackingEvents eventosManoDerecha;

        [Tooltip("Asset XRHandShape de palma abierta (ej. 'Open Hand Shape' del sample Gestures de XR Hands).")]
        [SerializeField] private XRHandShape formaPalmaAbierta;

        [Tooltip("Tiempo mínimo que debe mantenerse la palma abierta en zona alta para confirmar el gesto.")]
        [SerializeField, Min(0f)] private float tiempoConfirmacionPalma = 0.08f;

        [Header("Háptica de Mandos (opcional)")]
        [SerializeField] private HapticImpulsePlayer hapticaIzquierda;
        [SerializeField] private HapticImpulsePlayer hapticaDerecha;
        [SerializeField] private bool vibrarAlEntrarZonaAlta = true;
        [SerializeField, Range(0f, 1f)] private float amplitudZonaAlta = 0.15f;
        [SerializeField, Range(0f, 1f)] private float amplitudCambio = 0.60f;
        [SerializeField, Range(0f, 1f)] private float amplitudTope = 0.25f;

        // Propiedades útiles para que el script de braceo (con Grip pulsado) pause un brazo mientras cambia de carril.
        public bool BrazoIzquierdoEnZonaAlta { get; private set; }
        public bool BrazoDerechoEnZonaAlta { get; private set; }
        public bool PuedeBracearIzquierda => !BrazoIzquierdoEnZonaAlta;
        public bool PuedeBracearDerecha => !BrazoDerechoEnZonaAlta;

        public Transform MandoIzquierdo => mandoIzquierdo;
        public Transform MandoDerecho => mandoDerecho;
        public Transform ManoTrackingIzquierda => manoTrackingIzquierda;
        public Transform ManoTrackingDerecha => manoTrackingDerecha;
        public Transform OrigenTrackingXR => origenTrackingXR;
        public XRHandTrackingEvents EventosManoIzquierda => eventosManoIzquierda;
        public XRHandTrackingEvents EventosManoDerecha => eventosManoDerecha;
        public HapticImpulsePlayer HapticaIzquierda => hapticaIzquierda;
        public HapticImpulsePlayer HapticaDerecha => hapticaDerecha;

        public bool PalmaIzquierdaAbierta { get; private set; }
        public bool PalmaDerechaAbierta { get; private set; }

        private float _bufferTriggerIzquierdoExpira = -1f;
        private float _bufferTriggerDerechoExpira = -1f;

        private bool _esperandoRearmeManoIzquierda;
        private bool _esperandoRearmeManoDerecha;
        private float _tiempoPalmaIzquierdaEnZona;
        private float _tiempoPalmaDerechaEnZona;

        private bool _poseTrackingIzquierdaValida;
        private bool _poseTrackingDerechaValida;
        private Vector3 _posWorldManoIzquierda;
        private Vector3 _posWorldManoDerecha;

        private void Awake()
        {
            if (vagonetaCarriles == null)
                vagonetaCarriles = GetComponent<VagonetaCarriles>();

            if (cabezaXR == null && Camera.main != null)
                cabezaXR = Camera.main.transform;

            if (origenTrackingXR == null && cabezaXR != null)
                origenTrackingXR = cabezaXR.parent;
        }

        private void OnEnable()
        {
            SuscribirAccion(triggerIzquierdo, OnTriggerIzquierdoPerformed);
            SuscribirAccion(triggerDerecho, OnTriggerDerechoPerformed);

            if (eventosManoIzquierda != null)
                eventosManoIzquierda.jointsUpdated.AddListener(OnJointsManoIzquierdaActualizados);

            if (eventosManoDerecha != null)
                eventosManoDerecha.jointsUpdated.AddListener(OnJointsManoDerechaActualizados);
        }

        private void OnDisable()
        {
            DesuscribirAccion(triggerIzquierdo, OnTriggerIzquierdoPerformed);
            DesuscribirAccion(triggerDerecho, OnTriggerDerechoPerformed);

            if (eventosManoIzquierda != null)
                eventosManoIzquierda.jointsUpdated.RemoveListener(OnJointsManoIzquierdaActualizados);

            if (eventosManoDerecha != null)
                eventosManoDerecha.jointsUpdated.RemoveListener(OnJointsManoDerechaActualizados);
        }

        private void Update()
        {
            if (vagonetaCarriles == null || cabezaXR == null) return;

            bool usandoManos = EstaEnModoManos();

            bool estabaIzqArriba = BrazoIzquierdoEnZonaAlta;
            bool estabaDerArriba = BrazoDerechoEnZonaAlta;

            BrazoIzquierdoEnZonaAlta = EvaluarZonaAltaMano(esIzquierda: true, usandoManos, estabaIzqArriba);
            BrazoDerechoEnZonaAlta = EvaluarZonaAltaMano(esIzquierda: false, usandoManos, estabaDerArriba);

            // Micro-feedback háptico al cruzar el umbral de altura con mandos.
            if (!usandoManos && vibrarAlEntrarZonaAlta && vagonetaCarriles.PuedeCambiarAhora())
            {
                if (!estabaIzqArriba && BrazoIzquierdoEnZonaAlta)
                    EnviarHaptica(hapticaIzquierda, amplitudZonaAlta, 0.04f);

                if (!estabaDerArriba && BrazoDerechoEnZonaAlta)
                    EnviarHaptica(hapticaDerecha, amplitudZonaAlta, 0.04f);
            }

            if (usandoManos)
            {
                ProcesarHandTracking();
            }
            else
            {
                ProcesarBufferMandos();
            }
        }

        /// <summary>
        /// Devuelve true si actualmente está activo el modo Sin Mandos (Hand Tracking).
        /// </summary>
        public bool EstaEnModoManos()
        {
            if (modoControl == ModoControlCarrilVR.Manos) return true;
            if (modoControl == ModoControlCarrilVR.Mandos) return false;

            XRInputModalityManager.InputMode modoXRI = XRInputModalityManager.currentInputMode.Value;
            if (modoXRI == XRInputModalityManager.InputMode.TrackedHand)
                return true;

            if (modoXRI == XRInputModalityManager.InputMode.MotionController)
                return false;

            // Respaldo: si XRInputModalityManager no tiene prefabs de manos asignados, comprobamos XR Hands directamente.
            bool izqTrackeada = eventosManoIzquierda != null && eventosManoIzquierda.handIsTracked;
            bool derTrackeada = eventosManoDerecha != null && eventosManoDerecha.handIsTracked;
            return izqTrackeada || derTrackeada;
        }

        public void SetModoControl(ModoControlCarrilVR nuevoModo)
        {
            modoControl = nuevoModo;
        }

        #region Detección nativa XR Hands (Palma abierta) + Callbacks públicos opcionales

        private void OnJointsManoIzquierdaActualizados(XRHandJointsUpdatedEventArgs args)
        {
            bool tracked = args.hand.isTracked;
            _poseTrackingIzquierdaValida = tracked;

            if (!tracked)
            {
                SetPalmaIzquierdaAbierta(false);
                return;
            }

            _posWorldManoIzquierda = ConvertirPoseAMundo(args.hand.rootPose.position);

            if (formaPalmaAbierta != null)
            {
                SetPalmaIzquierdaAbierta(formaPalmaAbierta.CheckConditions(args));
            }
        }

        private void OnJointsManoDerechaActualizados(XRHandJointsUpdatedEventArgs args)
        {
            bool tracked = args.hand.isTracked;
            _poseTrackingDerechaValida = tracked;

            if (!tracked)
            {
                SetPalmaDerechaAbierta(false);
                return;
            }

            _posWorldManoDerecha = ConvertirPoseAMundo(args.hand.rootPose.position);

            if (formaPalmaAbierta != null)
            {
                SetPalmaDerechaAbierta(formaPalmaAbierta.CheckConditions(args));
            }
        }

        public void SetPalmaIzquierdaAbierta(bool abierta)
        {
            PalmaIzquierdaAbierta = abierta;
            if (!abierta)
            {
                _esperandoRearmeManoIzquierda = false;
                _tiempoPalmaIzquierdaEnZona = 0f;
            }
        }

        public void SetPalmaDerechaAbierta(bool abierta)
        {
            PalmaDerechaAbierta = abierta;
            if (!abierta)
            {
                _esperandoRearmeManoDerecha = false;
                _tiempoPalmaDerechaEnZona = 0f;
            }
        }

        // Atajos sin parámetros por si también se quisieran conectar desde UnityEvents externos.
        public void OnPalmaIzquierdaAbierta() => SetPalmaIzquierdaAbierta(true);
        public void OnPalmaIzquierdaCerrada() => SetPalmaIzquierdaAbierta(false);
        public void OnPalmaDerechaAbierta() => SetPalmaDerechaAbierta(true);
        public void OnPalmaDerechaCerrada() => SetPalmaDerechaAbierta(false);

        #endregion

        #region Lógica Modo Mandos (Subir brazo + Trigger, sin soltar Grip)

        private void OnTriggerIzquierdoPerformed(InputAction.CallbackContext _)
        {
            if (EstaEnModoManos()) return;

            if (!requerirBrazoArribaEnMandos || BrazoIzquierdoEnZonaAlta)
            {
                EjecutarCambioConMando(esIzquierda: true);
                _bufferTriggerIzquierdoExpira = -1f;
            }
            else
            {
                _bufferTriggerIzquierdoExpira = Time.time + ventanaBufferTrigger;
            }
        }

        private void OnTriggerDerechoPerformed(InputAction.CallbackContext _)
        {
            if (EstaEnModoManos()) return;

            if (!requerirBrazoArribaEnMandos || BrazoDerechoEnZonaAlta)
            {
                EjecutarCambioConMando(esIzquierda: false);
                _bufferTriggerDerechoExpira = -1f;
            }
            else
            {
                _bufferTriggerDerechoExpira = Time.time + ventanaBufferTrigger;
            }
        }

        private void ProcesarBufferMandos()
        {
            if (Time.time <= _bufferTriggerIzquierdoExpira && BrazoIzquierdoEnZonaAlta)
            {
                _bufferTriggerIzquierdoExpira = -1f;
                EjecutarCambioConMando(esIzquierda: true);
            }

            if (Time.time <= _bufferTriggerDerechoExpira && BrazoDerechoEnZonaAlta)
            {
                _bufferTriggerDerechoExpira = -1f;
                EjecutarCambioConMando(esIzquierda: false);
            }
        }

        private void EjecutarCambioConMando(bool esIzquierda)
        {
            if (vagonetaCarriles == null || !vagonetaCarriles.PuedeCambiarAhora()) return;

            bool cambioExitoso = esIzquierda
                ? vagonetaCarriles.MoverIzquierda()
                : vagonetaCarriles.MoverDerecha();

            HapticImpulsePlayer haptica = esIzquierda ? hapticaIzquierda : hapticaDerecha;
            if (cambioExitoso)
            {
                EnviarHaptica(haptica, amplitudCambio, 0.08f);
            }
            else
            {
                EnviarHaptica(haptica, amplitudTope, 0.05f);
            }
        }

        #endregion

        #region Lógica Modo Manos (Subir brazo + Palma abierta)

        private void ProcesarHandTracking()
        {
            ProcesarManoTracking(
                esIzquierda: true,
                enZonaAlta: BrazoIzquierdoEnZonaAlta,
                palmaAbierta: PalmaIzquierdaAbierta,
                ref _esperandoRearmeManoIzquierda,
                ref _tiempoPalmaIzquierdaEnZona);

            ProcesarManoTracking(
                esIzquierda: false,
                enZonaAlta: BrazoDerechoEnZonaAlta,
                palmaAbierta: PalmaDerechaAbierta,
                ref _esperandoRearmeManoDerecha,
                ref _tiempoPalmaDerechaEnZona);
        }

        private void ProcesarManoTracking(
            bool esIzquierda,
            bool enZonaAlta,
            bool palmaAbierta,
            ref bool esperandoRearme,
            ref float tiempoEnGesto)
        {
            // Se rearma al bajar el brazo por debajo de la histéresis o al cerrar la palma.
            if (!enZonaAlta || !palmaAbierta)
            {
                esperandoRearme = false;
                tiempoEnGesto = 0f;
                return;
            }

            if (esperandoRearme) return;
            if (!vagonetaCarriles.PuedeCambiarAhora()) return;

            tiempoEnGesto += Time.deltaTime;
            if (tiempoEnGesto < tiempoConfirmacionPalma) return;

            esperandoRearme = true;
            tiempoEnGesto = 0f;

            if (esIzquierda)
                vagonetaCarriles.MoverIzquierda();
            else
                vagonetaCarriles.MoverDerecha();
        }

        #endregion

        #region Utilidades

        private bool EvaluarZonaAltaMano(bool esIzquierda, bool usandoManos, bool estabaEnZonaAlta)
        {
            if (!IntentarObtenerAlturaWorldMano(esIzquierda, usandoManos, out float manoY))
                return false;

            float alturaRelativa = manoY - cabezaXR.position.y;
            float umbral = estabaEnZonaAlta
                ? offsetAlturaActivacion - histeresisBajada
                : offsetAlturaActivacion;

            return alturaRelativa >= umbral;
        }

        private bool IntentarObtenerAlturaWorldMano(bool esIzquierda, bool usandoManos, out float worldY)
        {
            if (usandoManos)
            {
                Transform tMano = esIzquierda ? manoTrackingIzquierda : manoTrackingDerecha;
                if (tMano != null && tMano.gameObject.activeInHierarchy)
                {
                    worldY = tMano.position.y;
                    return true;
                }

                bool poseValida = esIzquierda ? _poseTrackingIzquierdaValida : _poseTrackingDerechaValida;
                if (poseValida)
                {
                    worldY = esIzquierda ? _posWorldManoIzquierda.y : _posWorldManoDerecha.y;
                    return true;
                }

                worldY = 0f;
                return false;
            }

            Transform mando = esIzquierda ? mandoIzquierdo : mandoDerecho;
            if (mando != null && mando.gameObject.activeInHierarchy)
            {
                worldY = mando.position.y;
                return true;
            }

            worldY = 0f;
            return false;
        }

        private Vector3 ConvertirPoseAMundo(Vector3 posicionLocalTracking)
        {
            if (origenTrackingXR != null)
                return origenTrackingXR.TransformPoint(posicionLocalTracking);

            return transform.TransformPoint(posicionLocalTracking);
        }

        private static void SuscribirAccion(InputActionProperty prop, System.Action<InputAction.CallbackContext> callback)
        {
            InputAction accion = prop.action;
            if (accion == null) return;

            accion.performed += callback;
            if (!accion.enabled)
                accion.Enable();
        }

        private static void DesuscribirAccion(InputActionProperty prop, System.Action<InputAction.CallbackContext> callback)
        {
            InputAction accion = prop.action;
            if (accion == null) return;

            accion.performed -= callback;
            if (prop.reference == null)
                accion.Disable();
        }

        private static void EnviarHaptica(HapticImpulsePlayer player, float amplitud, float duracion)
        {
            if (player != null && amplitud > 0f && duracion > 0f)
            {
                player.SendHapticImpulse(amplitud, duracion);
            }
        }

        private void OnDrawGizmosSelected()
        {
            if (cabezaXR == null) return;

            Vector3 centro = cabezaXR.position;
            float yActivacion = centro.y + offsetAlturaActivacion;
            float yRearme = yActivacion - histeresisBajada;

            Gizmos.color = Color.green;
            Gizmos.DrawWireCube(new Vector3(centro.x, yActivacion, centro.z), new Vector3(1.2f, 0.01f, 0.8f));

            Gizmos.color = Color.yellow;
            Gizmos.DrawWireCube(new Vector3(centro.x, yRearme, centro.z), new Vector3(1.2f, 0.01f, 0.8f));
        }

        #endregion
    }
}

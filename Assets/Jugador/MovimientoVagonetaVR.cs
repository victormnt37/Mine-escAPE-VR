using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace MineEscape
{
    public enum ModoAvanceVagoneta
    {
        /// <summary>Endless runner (GDD): la vagoneta permanece fija en Z y la cueva curva gira infinitamente hacia el jugador siguiendo los 3 raíles.</summary>
        GirarCuevaInfinita,
        /// <summary>Desplaza objetos lineales hacia atrás sin curva (para escenarios rectos).</summary>
        MoverEntornoRecto,
        /// <summary>Mueve el propio objeto VagonetaPlayer hacia adelante.</summary>
        MoverVagonetaRecto
    }

    /// <summary>
    /// Convierte la velocidad de BraceoVagonetaVR en movimiento real de endless runner:
    /// - Por defecto (GirarCuevaInfinita): mantiene la vagoneta fija en el eje de avance (solo cambia entre los 3 raíles)
    ///   y hace girar infinitamente los tramos de la cueva alrededor de su centro de curvatura exacto,
    ///   reciclándolos de atrás hacia delante sin cortes y siguiendo la curva de los 3 raíles al milímetro.
    /// </summary>
    public class MovimientoVagonetaVR : MonoBehaviour
    {
        [Header("Referencias")]
        [SerializeField] private BraceoVagonetaVR braceo;
        [SerializeField] private VagonetaCarriles carriles;

        [Header("Modo de avance (Endless Runner)")]
        [SerializeField] private ModoAvanceVagoneta modoAvance = ModoAvanceVagoneta.GirarCuevaInfinita;

        [Tooltip("Multiplicador visual de la velocidad del braceo en metros/segundo.")]
        [SerializeField, Min(0.05f)] private float escalaVelocidad = 0.5f;

        [Tooltip("Velocidad mínima constante aunque no bracees (0 = se frena por completo como indica el GDD).")]
        [SerializeField, Min(0f)] private float velocidadBaseConstante = 0f;

        [Header("Túnel Curvo Infinito (GirarCuevaInfinita)")]
        [Tooltip("Opcional: arrastra el objeto 'Cueva'. Si se deja vacío, se busca automáticamente en la escena.")]
        [SerializeField] private Transform tramoBaseCueva;

        [Tooltip("Número total de tramos activos formando el anillo infinito (4 = 1 detrás + actual + 2 delante).")]
        [SerializeField, Range(3, 6)] private int cantidadTramosInfinitos = 4;

        [Tooltip("Ángulo (en grados) que abarca cada tramo de Cueva. En tu modelo actual es exactamente 50°.")]
        [SerializeField, Min(5f)] private float anguloPorTramo = 50f;

        [Tooltip("Opcional: objetos adicionales (obstáculos, plátanos, decoración) que también deben girar siguiendo la curva de la cueva.")]
        [SerializeField] private Transform[] objetosEntornoExtra;

        [Header("Integración con GameManager")]
        [SerializeField] private bool soloEnEstadoJuego = true;

        /// <summary>Velocidad lineal actual en metros/segundo.</summary>
        public float VelocidadAvanceActual { get; private set; }

        /// <summary>Velocidad angular actual del túnel en grados/segundo (para sincronizar obstáculos y plátanos en curva).</summary>
        public float VelocidadAngularGrados { get; private set; }

        /// <summary>Centro de curvatura calculado automáticamente a partir de los raíles de Cueva.</summary>
        public Vector3 CentroCurvatura { get; private set; }

        /// <summary>Radio del raíl central respecto a CentroCurvatura.</summary>
        public float RadioCarrilCentral { get; private set; } = 20.27f;

        private readonly List<Transform> _pivotesTramos = new List<Transform>();
        private readonly List<float> _angulosTramos = new List<float>();
        private bool _tunelCurvoInicializado;

        private void Awake()
        {
            if (braceo == null)
                braceo = GetComponent<BraceoVagonetaVR>();

            if (carriles == null)
                carriles = GetComponent<VagonetaCarriles>();
        }

        private void Start()
        {
            if (carriles != null)
                carriles.PosicionControladaExternamente = false;

            if (modoAvance == ModoAvanceVagoneta.GirarCuevaInfinita)
            {
                InicializarTunelCurvoInfinito();
            }
        }

        private void Update()
        {
            if (!PuedeAvanzarAhora())
            {
                VelocidadAvanceActual = 0f;
                VelocidadAngularGrados = 0f;
                return;
            }

            float velBraceo = braceo != null ? braceo.VelocidadActual : 0f;
            VelocidadAvanceActual = velocidadBaseConstante + velBraceo * escalaVelocidad;

            if (VelocidadAvanceActual <= 0.0001f)
            {
                VelocidadAngularGrados = 0f;
                return;
            }

            switch (modoAvance)
            {
                case ModoAvanceVagoneta.GirarCuevaInfinita:
                    ActualizarTunelCurvoInfinito(Time.deltaTime);
                    break;

                case ModoAvanceVagoneta.MoverEntornoRecto:
                    VelocidadAngularGrados = 0f;
                    MoverEntornoLineal(Time.deltaTime);
                    break;

                case ModoAvanceVagoneta.MoverVagonetaRecto:
                    VelocidadAngularGrados = 0f;
                    transform.position += transform.forward * (VelocidadAvanceActual * Time.deltaTime);
                    break;
            }
        }

        /// <summary>
        /// Helper para que cualquier obstáculo o plátano gire exactamente siguiendo la curva de los 3 raíles hacia el jugador.
        /// </summary>
        public void AvanzarObjetoPorCurva(Transform objeto, float deltaTime)
        {
            if (objeto == null || !_tunelCurvoInicializado || VelocidadAngularGrados <= 0.0001f)
                return;

            objeto.RotateAround(CentroCurvatura, Vector3.up, VelocidadAngularGrados * deltaTime);
        }

        private void InicializarTunelCurvoInfinito()
        {
            if (tramoBaseCueva == null)
            {
                GameObject cuevaObj = GameObject.Find("Cueva");
                if (cuevaObj != null)
                    tramoBaseCueva = cuevaObj.transform;
            }

            if (tramoBaseCueva == null)
            {
                Debug.LogWarning("[MovimientoVagonetaVR] No se encontró el objeto 'Cueva' para girar el túnel infinito.");
                return;
            }

            if (!CalcularCurvaturaDesdeRailes(tramoBaseCueva, out Vector3 centro, out float radio))
            {
                Debug.LogWarning("[MovimientoVagonetaVR] No se pudieron leer Rail.009 / Rail.007 / Rail.005 dentro de 'Cueva'.");
                return;
            }

            CentroCurvatura = centro;
            RadioCarrilCentral = radio;

            // Si existe 'Cueva (1)' precolocada en la escena, leemos su ángulo exacto y la ocultamos
            // para reemplazarla por el anillo limpio reciclable sin solapamientos.
            GameObject cuevaExtra = GameObject.Find("Cueva (1)");
            if (cuevaExtra != null && cuevaExtra.transform != tramoBaseCueva)
            {
                float anguloDetectado = Quaternion.Angle(tramoBaseCueva.rotation, cuevaExtra.transform.rotation);
                if (anguloDetectado > 10f && anguloDetectado < 120f)
                    anguloPorTramo = anguloDetectado;

                cuevaExtra.SetActive(false);
            }

            GameObject contenedorAnillo = new GameObject("AnilloCuevaInfinita");
            contenedorAnillo.transform.position = CentroCurvatura;
            contenedorAnillo.transform.rotation = Quaternion.identity;

            _pivotesTramos.Clear();
            _angulosTramos.Clear();

            // Creamos el anillo de tramos:
            // índice 0 -> 0° (tramo actual bajo la vagoneta, usando la propia 'Cueva')
            // índice 1 -> -50° (delante)
            // índice 2 -> -100° (más delante)
            // índice 3 -> +50° (detrás, para que al girar la cabeza 360° se vea túnel y no vacío)
            int total = Mathf.Max(3, cantidadTramosInfinitos);

            // Primero clonamos los tramos adicionales antes de mover tramoBaseCueva
            List<Transform> tramos = new List<Transform>(total) { tramoBaseCueva };
            for (int i = 1; i < total; i++)
            {
                GameObject clon = Instantiate(tramoBaseCueva.gameObject, tramoBaseCueva.position, tramoBaseCueva.rotation);
                clon.name = $"Cueva_Tramo_{i}";
                tramos.Add(clon.transform);
            }

            for (int i = 0; i < total; i++)
            {
                float anguloInicial = (i == total - 1) ? anguloPorTramo : -i * anguloPorTramo;

                GameObject pivote = new GameObject($"PivoteTramo_{i}");
                pivote.transform.SetParent(contenedorAnillo.transform, false);
                pivote.transform.localPosition = Vector3.zero;
                pivote.transform.localRotation = Quaternion.identity;

                // Emparentamos en posición 0° y luego giramos el pivote a su ángulo exacto del anillo.
                tramos[i].SetParent(pivote.transform, true);
                pivote.transform.localRotation = Quaternion.Euler(0f, anguloInicial, 0f);

                _pivotesTramos.Add(pivote.transform);
                _angulosTramos.Add(anguloInicial);
            }

            _tunelCurvoInicializado = true;
        }

        private void ActualizarTunelCurvoInfinito(float dt)
        {
            if (!_tunelCurvoInicializado || RadioCarrilCentral <= 0.01f)
                return;

            // Velocidad angular exacta en grados/segundo para recorrer VelocidadAvanceActual metros/s sobre el raíl central.
            VelocidadAngularGrados = (VelocidadAvanceActual / RadioCarrilCentral) * Mathf.Rad2Deg;
            float deltaGrados = VelocidadAngularGrados * dt;

            float spanTotal = _pivotesTramos.Count * anguloPorTramo;
            // Cuando un tramo ya queda completamente por detrás del jugador (+1.25 tramos), salta al frente de la cola.
            float umbralReciclajeAtras = anguloPorTramo * 1.25f;

            for (int i = 0; i < _pivotesTramos.Count; i++)
            {
                float nuevoAngulo = _angulosTramos[i] + deltaGrados;
                while (nuevoAngulo >= umbralReciclajeAtras)
                {
                    nuevoAngulo -= spanTotal;
                }

                _angulosTramos[i] = nuevoAngulo;
                _pivotesTramos[i].localRotation = Quaternion.Euler(0f, nuevoAngulo, 0f);
            }

            if (objetosEntornoExtra != null)
            {
                for (int i = 0; i < objetosEntornoExtra.Length; i++)
                {
                    if (objetosEntornoExtra[i] != null)
                    {
                        objetosEntornoExtra[i].RotateAround(CentroCurvatura, Vector3.up, deltaGrados);
                    }
                }
            }
        }

        private void MoverEntornoLineal(float dt)
        {
            if (objetosEntornoExtra == null) return;

            Vector3 desplazamiento = transform.forward * (VelocidadAvanceActual * dt);
            for (int i = 0; i < objetosEntornoExtra.Length; i++)
            {
                if (objetosEntornoExtra[i] != null)
                    objetosEntornoExtra[i].position -= desplazamiento;
            }
        }

        private bool PuedeAvanzarAhora()
        {
            if (soloEnEstadoJuego && GameManager.Instance != null)
            {
                return GameManager.Instance.CurrentGameState == GameState.Juego;
            }
            return true;
        }

        private static bool CalcularCurvaturaDesdeRailes(Transform cueva, out Vector3 centroWorld, out float radio)
        {
            Transform r0 = BuscarHijoPorNombre(cueva, "Rail.009");
            Transform rMid = BuscarHijoPorNombre(cueva, "Rail.007");
            Transform rEnd = BuscarHijoPorNombre(cueva, "Rail.005");

            if (r0 == null || rMid == null || rEnd == null)
            {
                centroWorld = Vector3.zero;
                radio = 20.27f;
                return false;
            }

            Vector2 p1 = new Vector2(r0.position.x, r0.position.z);
            Vector2 p2 = new Vector2(rMid.position.x, rMid.position.z);
            Vector2 p3 = new Vector2(rEnd.position.x, rEnd.position.z);

            if (!CalcularCirculoDesde3Puntos(p1, p2, p3, out Vector2 centro2D, out radio))
            {
                centroWorld = Vector3.zero;
                radio = 20.27f;
                return false;
            }

            centroWorld = new Vector3(centro2D.x, r0.position.y, centro2D.y);
            return true;
        }

        private static bool CalcularCirculoDesde3Puntos(Vector2 p1, Vector2 p2, Vector2 p3, out Vector2 centro, out float radio)
        {
            float d = 2f * (p1.x * (p2.y - p3.y) + p2.x * (p3.y - p1.y) + p3.x * (p1.y - p2.y));
            if (Mathf.Abs(d) < 0.0001f)
            {
                centro = Vector2.zero;
                radio = 0f;
                return false;
            }

            float p1Sq = p1.x * p1.x + p1.y * p1.y;
            float p2Sq = p2.x * p2.x + p2.y * p2.y;
            float p3Sq = p3.x * p3.x + p3.y * p3.y;

            float ux = (p1Sq * (p2.y - p3.y) + p2Sq * (p3.y - p1.y) + p3Sq * (p1.y - p2.y)) / d;
            float uy = (p1Sq * (p3.x - p2.x) + p2Sq * (p1.x - p3.x) + p3Sq * (p2.x - p1.x)) / d;

            centro = new Vector2(ux, uy);
            radio = Vector2.Distance(p1, centro);
            return radio > 0.1f;
        }

        private static Transform BuscarHijoPorNombre(Transform raiz, string nombreExacto)
        {
            foreach (Transform t in raiz.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == nombreExacto)
                    return t;
            }
            return null;
        }

        private void OnDrawGizmosSelected()
        {
            Transform cuevaRef = tramoBaseCueva;
            if (cuevaRef == null)
            {
                GameObject cObj = GameObject.Find("Cueva");
                if (cObj != null) cuevaRef = cObj.transform;
            }

            if (cuevaRef == null) return;
            if (!CalcularCurvaturaDesdeRailes(cuevaRef, out Vector3 centro, out float radio)) return;

            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(centro, 0.5f);

            // Dibuja el arco del raíl central para comprobar visualmente el encaje en Scene view.
            Gizmos.color = Color.green;
            Vector3 anterior = Vector3.zero;
            for (int deg = -50; deg <= 100; deg += 5)
            {
                float rad = deg * Mathf.Deg2Rad;
                Vector3 punto = centro + new Vector3(Mathf.Cos(rad) * radio, 0f, Mathf.Sin(rad) * radio);
                if (deg > -50)
                    Gizmos.DrawLine(anterior, punto);
                anterior = punto;
            }
        }

#if UNITY_EDITOR
        private void Reset()
        {
            if (braceo == null)
                braceo = GetComponent<BraceoVagonetaVR>();

            if (carriles == null)
                carriles = GetComponent<VagonetaCarriles>();
        }

        [ContextMenu("Montar Vagoneta, Mono Isidro y XR Origin en el Raíl Central")]
        private void MontarJugadorYMonoEnRailCentral()
        {
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Montar Vagoneta, Isidro y XR Origin");
            int undoGroup = Undo.GetCurrentGroup();

            if (braceo == null) braceo = GetComponent<BraceoVagonetaVR>();
            if (carriles == null) carriles = GetComponent<VagonetaCarriles>();

            // 1. Calcular posición exacta del raíl central y separación entre raíles a partir de 'Cueva'
            float distanciaCarriles = 1.54f;
            Vector3 posInicio = new Vector3(2.68f, 0.22f, -4.31f);
            Quaternion rotInicio = Quaternion.identity;

            GameObject cueva = GameObject.Find("Cueva");
            if (cueva != null)
            {
                tramoBaseCueva = cueva.transform;
                Transform railIzq = BuscarHijoPorNombre(cueva.transform, "Rail");
                Transform railCentro = BuscarHijoPorNombre(cueva.transform, "Rail.009");
                Transform railDer = BuscarHijoPorNombre(cueva.transform, "Rail.010");

                if (railCentro != null)
                {
                    posInicio = railCentro.position;
                    rotInicio = cueva.transform.rotation;
                }

                if (railIzq != null && railCentro != null && railDer != null)
                {
                    float d1 = Vector3.Distance(railIzq.position, railCentro.position);
                    float d2 = Vector3.Distance(railCentro.position, railDer.position);
                    distanciaCarriles = (d1 + d2) * 0.5f;
                }
            }

            Undo.RecordObject(transform, "Alinear VagonetaPlayer al raíl central");
            transform.position = posInicio;
            transform.rotation = rotInicio;

            // 2. Sentar XR Origin (XR Rig) dentro de la vagoneta mirando hacia adelante
            XROrigin xrOrigin = GetComponentInChildren<XROrigin>(true);
            if (xrOrigin != null)
            {
                Undo.RecordObject(xrOrigin.transform, "Sentar XR Origin en la vagoneta");
                xrOrigin.transform.localPosition = new Vector3(0f, 0.15f, -0.05f);
                xrOrigin.transform.localRotation = Quaternion.identity;
            }

            // 3. Instanciar o reutilizar Animacion_isidro (mono + vagoneta sincronizados con Animator)
            GameObject modeloAnimado = null;
            IsidroEnVagonetaVR isidroExistente = GetComponentInChildren<IsidroEnVagonetaVR>(true);
            if (isidroExistente != null)
            {
                modeloAnimado = isidroExistente.gameObject;
            }
            else
            {
                GameObject fbxAsset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Animaciones/Animacion_isidro.fbx");
                if (fbxAsset != null)
                {
                    modeloAnimado = (GameObject)PrefabUtility.InstantiatePrefab(fbxAsset, transform);
                    Undo.RegisterCreatedObjectUndo(modeloAnimado, "Instanciar Animacion_isidro en vagoneta");
                    modeloAnimado.name = "Isidro_Vagoneta";
                }
            }

            if (modeloAnimado != null)
            {
                Undo.RecordObject(modeloAnimado.transform, "Colocar Isidro_Vagoneta");
                modeloAnimado.transform.localPosition = Vector3.zero;
                modeloAnimado.transform.localRotation = Quaternion.identity;
                modeloAnimado.transform.localScale = new Vector3(0.75f, 0.75f, 0.75f);

                Animator anim = modeloAnimado.GetComponentInChildren<Animator>(true);
                RuntimeAnimatorController controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Animaciones/IsidroAnimator.controller");
                if (anim != null && controller != null)
                {
                    Undo.RecordObject(anim, "Asignar IsidroAnimator");
                    anim.runtimeAnimatorController = controller;
                }

                IsidroEnVagonetaVR ctrlIsidro = modeloAnimado.GetComponent<IsidroEnVagonetaVR>();
                if (ctrlIsidro == null)
                    ctrlIsidro = Undo.AddComponent<IsidroEnVagonetaVR>(modeloAnimado);

                SerializedObject soIsidro = new SerializedObject(ctrlIsidro);
                if (anim != null) soIsidro.FindProperty("animator").objectReferenceValue = anim;
                if (braceo != null) soIsidro.FindProperty("braceo").objectReferenceValue = braceo;
                if (carriles != null) soIsidro.FindProperty("carriles").objectReferenceValue = carriles;
                soIsidro.ApplyModifiedProperties();

                Transform vagonetaSuelta = transform.Find("Vagoneta");
                if (vagonetaSuelta != null && vagonetaSuelta.gameObject != modeloAnimado)
                {
                    Undo.RecordObject(vagonetaSuelta.gameObject, "Desactivar Vagoneta duplicada");
                    vagonetaSuelta.gameObject.SetActive(false);
                }

                if (carriles != null)
                {
                    SerializedObject soCarriles = new SerializedObject(carriles);
                    soCarriles.FindProperty("modeloVisualVagoneta").objectReferenceValue = modeloAnimado.transform;
                    soCarriles.FindProperty("distanciaEntreCarriles").floatValue = distanciaCarriles;
                    soCarriles.ApplyModifiedProperties();
                }
            }

            // 4. Desactivar restos del menú en Gameplay (Isidro suelto agarrable y PicoMenu)
            foreach (PicoMenu pico in Object.FindObjectsByType<PicoMenu>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (pico.gameObject.activeSelf)
                {
                    Undo.RecordObject(pico.gameObject, "Desactivar PicoMenu en Gameplay");
                    pico.gameObject.SetActive(false);
                }
            }

            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (t.name == "Isidro" && !t.IsChildOf(transform) && t.gameObject.activeSelf)
                {
                    Undo.RecordObject(t.gameObject, "Desactivar Isidro suelto fuera de la vagoneta");
                    t.gameObject.SetActive(false);
                }
            }

            // Asegurar modo GirarCuevaInfinita en este componente
            SerializedObject soMov = new SerializedObject(this);
            soMov.FindProperty("modoAvance").intValue = (int)ModoAvanceVagoneta.GirarCuevaInfinita;
            if (cueva != null) soMov.FindProperty("tramoBaseCueva").objectReferenceValue = cueva.transform;
            soMov.ApplyModifiedProperties();

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());

            Debug.Log($"[MovimientoVagonetaVR] Listo: VagonetaPlayer fija en raíl central {posInicio}, distancia carriles = {distanciaCarriles:F2}m, modo GirarCuevaInfinita.");
        }
#endif
    }
}

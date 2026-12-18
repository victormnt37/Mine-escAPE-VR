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
        /// <summary>Avanza el propio objeto VagonetaPlayer por los raíles (ideal para probar la escena actual).</summary>
        MoverVagoneta,
        /// <summary>Mantiene fija la vagoneta en Z y desplaza los objetos del entorno hacia el jugador (estilo túnel infinito del GDD).</summary>
        MoverEntorno
    }

    /// <summary>
    /// Convierte la velocidad calculada por BraceoVagonetaVR en desplazamiento real en la escena.
    /// También incluye un ContextMenu (icono ⋮ en el Inspector) para alinear en 1 clic VagonetaPlayer,
    /// XR Origin y el mono animado Isidro sobre el raíl central de Gameplay.unity.
    /// </summary>
    public class MovimientoVagonetaVR : MonoBehaviour
    {
        [Header("Referencias")]
        [SerializeField] private BraceoVagonetaVR braceo;
        [SerializeField] private VagonetaCarriles carriles;

        [Header("Modo de avance")]
        [Tooltip("MoverVagoneta mueve este objeto hacia adelante. MoverEntorno deja fija la vagoneta en Z y mueve los objetosEntorno hacia atrás.")]
        [SerializeField] private ModoAvanceVagoneta modoAvance = ModoAvanceVagoneta.MoverVagoneta;

        [Tooltip("Multiplicador visual de la velocidad del braceo en metros/segundo.")]
        [SerializeField, Min(0.05f)] private float escalaVelocidad = 0.5f;

        [Tooltip("Velocidad mínima constante aunque no bracees (0 = se frena por completo como indica el GDD).")]
        [SerializeField, Min(0f)] private float velocidadBaseConstante = 0f;

        [Tooltip("Solo usado en modo MoverEntorno: Transforms del túnel/obstáculos que se mueven hacia el jugador.")]
        [SerializeField] private Transform[] objetosEntorno;

        [Header("Integración con GameManager")]
        [SerializeField] private bool soloEnEstadoJuego = true;

        /// <summary>Velocidad final aplicada en metros/segundo (útil para spawners, audio de raíles o avalancha).</summary>
        public float VelocidadAvanceActual { get; private set; }

        private void Awake()
        {
            if (braceo == null)
                braceo = GetComponent<BraceoVagonetaVR>();

            if (carriles == null)
                carriles = GetComponent<VagonetaCarriles>();
        }

        private void Update()
        {
            if (!PuedeAvanzarAhora())
            {
                VelocidadAvanceActual = 0f;
                return;
            }

            float velBraceo = braceo != null ? braceo.VelocidadActual : 0f;
            VelocidadAvanceActual = velocidadBaseConstante + velBraceo * escalaVelocidad;

            if (VelocidadAvanceActual <= 0.0001f)
                return;

            Vector3 desplazamiento = transform.forward * (VelocidadAvanceActual * Time.deltaTime);

            if (modoAvance == ModoAvanceVagoneta.MoverVagoneta)
            {
                transform.position += desplazamiento;
            }
            else if (objetosEntorno != null)
            {
                for (int i = 0; i < objetosEntorno.Length; i++)
                {
                    if (objetosEntorno[i] != null)
                        objetosEntorno[i].position -= desplazamiento;
                }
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
            Vector3 posInicio = new Vector3(2.68f, 0.22f, -3.5f);
            Quaternion rotInicio = Quaternion.identity;

            GameObject cueva = GameObject.Find("Cueva");
            if (cueva != null)
            {
                Transform railIzq = BuscarHijoPorNombre(cueva.transform, "Rail");
                Transform railCentro = BuscarHijoPorNombre(cueva.transform, "Rail.009");
                Transform railDer = BuscarHijoPorNombre(cueva.transform, "Rail.010");

                if (railCentro != null)
                {
                    posInicio = new Vector3(railCentro.position.x, railCentro.position.y, railCentro.position.z + 0.8f);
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
                xrOrigin.transform.localPosition = new Vector3(0f, 0.25f, -0.05f);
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

                // Desactivar la vagoneta vacía separada si existe para no duplicar dos vagonetas
                Transform vagonetaSuelta = transform.Find("Vagoneta");
                if (vagonetaSuelta != null && vagonetaSuelta.gameObject != modeloAnimado)
                {
                    Undo.RecordObject(vagonetaSuelta.gameObject, "Desactivar Vagoneta duplicada");
                    vagonetaSuelta.gameObject.SetActive(false);
                }

                // Asignar Isidro_Vagoneta como modeloVisualVagoneta y actualizar distancia entre carriles
                if (carriles != null)
                {
                    SerializedObject soCarriles = new SerializedObject(carriles);
                    soCarriles.FindProperty("modeloVisualVagoneta").objectReferenceValue = modeloAnimado.transform;
                    soCarriles.FindProperty("distanciaEntreCarriles").floatValue = distanciaCarriles;
                    soCarriles.ApplyModifiedProperties();
                }
            }

            // 4. Desactivar restos del menú que no pintan nada en Gameplay (Isidro suelto agarrable y PicoMenu)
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

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());

            Debug.Log($"[MovimientoVagonetaVR] Listo: VagonetaPlayer alineado al raíl central en {posInicio}, distancia entre carriles = {distanciaCarriles:F2}m, Isidro_Vagoneta animado y XR Origin sentado dentro.");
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
#endif
    }
}

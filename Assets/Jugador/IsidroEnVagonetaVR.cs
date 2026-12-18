using System.Collections.Generic;
using UnityEngine;

namespace MineEscape
{
    /// <summary>
    /// Conecta el modelo animado de Isidro (Animacion_isidro + IsidroAnimator) dentro de la vagoneta
    /// con el braceo y los cambios de carril en VR.
    /// En primera persona oculta la cabeza/casco en LateUpdate para que no tape la cámara mientras ves su cuerpo y brazos.
    /// </summary>
    public class IsidroEnVagonetaVR : MonoBehaviour
    {
        private static readonly int ParamEstadoMovimiento = Animator.StringToHash("EstadoMovimiento");
        private static readonly int ParamSaltar = Animator.StringToHash("Saltar");

        [Header("Referencias")]
        [SerializeField] private Animator animator;
        [SerializeField] private BraceoVagonetaVR braceo;
        [SerializeField] private VagonetaCarriles carriles;

        [Header("Animación sincronizada con el braceo")]
        [Tooltip("Velocidad mínima de la vagoneta para pasar de Grab (quieto) a Run (braceando).")]
        [SerializeField, Min(0.05f)] private float umbralVelocidadBraceo = 0.4f;

        [SerializeField, Min(0.1f)] private float velocidadAnimMin = 0.75f;
        [SerializeField, Min(0.1f)] private float velocidadAnimMax = 2.0f;

        [Tooltip("Si está activo, dispara el trigger 'Saltar' del Animator al cambiar de carril.")]
        [SerializeField] private bool animarCambioCarril = false;

        [Header("Confort Primera Persona VR")]
        [Tooltip("Oculta el hueso Head y el casco en primera persona para que no tapen la vista de la cámara VR.")]
        [SerializeField] private bool ocultarCabezaEnPrimeraPersona = true;

        [Tooltip("Opcional: hueso de la cabeza. Si se deja vacío, busca automáticamente un hijo llamado 'Head'.")]
        [SerializeField] private Transform huesoCabeza;

        private readonly List<Renderer> _renderersCasco = new List<Renderer>();
        private Vector3 _escalaOriginalCabeza = Vector3.one;
        private bool _cabezaEncontrada;

        private void Awake()
        {
            if (animator == null)
                animator = GetComponentInChildren<Animator>(true);

            if (braceo == null)
                braceo = GetComponentInParent<BraceoVagonetaVR>();

            if (carriles == null)
                carriles = GetComponentInParent<VagonetaCarriles>();

            BuscarCabezaYCasco();
        }

        private void OnEnable()
        {
            if (carriles != null)
                carriles.OnCarrilCambiado += AlCambiarCarril;

            AplicarVisibilidadCasco(!ocultarCabezaEnPrimeraPersona);
        }

        private void OnDisable()
        {
            if (carriles != null)
                carriles.OnCarrilCambiado -= AlCambiarCarril;

            RestaurarCabezaYCasco();
        }

        private void Update()
        {
            if (animator == null || braceo == null) return;

            bool enMovimiento = braceo.VelocidadActual >= umbralVelocidadBraceo;
            animator.SetInteger(ParamEstadoMovimiento, enMovimiento ? 1 : 0);

            if (enMovimiento)
            {
                animator.speed = Mathf.Lerp(velocidadAnimMin, velocidadAnimMax, braceo.VelocidadNormalizada);
            }
            else
            {
                animator.speed = 1f;
            }
        }

        private void LateUpdate()
        {
            if (!_cabezaEncontrada || huesoCabeza == null) return;

            // En LateUpdate (tras el Animator) escalamos a 0 el hueso Head para evitar clipping con la cámara VR.
            huesoCabeza.localScale = ocultarCabezaEnPrimeraPersona ? Vector3.zero : _escalaOriginalCabeza;
            AplicarVisibilidadCasco(!ocultarCabezaEnPrimeraPersona);
        }

        public void SetOcultarCabeza(bool ocultar)
        {
            ocultarCabezaEnPrimeraPersona = ocultar;
            AplicarVisibilidadCasco(!ocultar);

            if (!ocultar && _cabezaEncontrada && huesoCabeza != null)
            {
                huesoCabeza.localScale = _escalaOriginalCabeza;
            }
        }

        private void AlCambiarCarril(int _)
        {
            if (animarCambioCarril && animator != null)
            {
                animator.SetTrigger(ParamSaltar);
            }
        }

        private void BuscarCabezaYCasco()
        {
            Transform[] hijos = GetComponentsInChildren<Transform>(true);

            if (huesoCabeza == null)
            {
                foreach (Transform t in hijos)
                {
                    if (t.name.Equals("Head", System.StringComparison.OrdinalIgnoreCase))
                    {
                        huesoCabeza = t;
                        break;
                    }
                }
            }

            if (huesoCabeza != null)
            {
                _escalaOriginalCabeza = huesoCabeza.localScale;
                _cabezaEncontrada = true;
            }

            _renderersCasco.Clear();
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r.name.IndexOf("Casco", System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _renderersCasco.Add(r);
                }
            }
        }

        private void AplicarVisibilidadCasco(bool visible)
        {
            for (int i = 0; i < _renderersCasco.Count; i++)
            {
                if (_renderersCasco[i] != null && _renderersCasco[i].enabled != visible)
                {
                    _renderersCasco[i].enabled = visible;
                }
            }
        }

        private void RestaurarCabezaYCasco()
        {
            if (_cabezaEncontrada && huesoCabeza != null)
                huesoCabeza.localScale = _escalaOriginalCabeza;

            AplicarVisibilidadCasco(true);
        }
    }
}

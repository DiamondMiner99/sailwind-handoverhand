using UnityEngine;
using UnityEngine.SceneManagement;

namespace SailwindHandOverHand
{
    /// <summary>
    /// Checks the hold every frame and draws the hand's length of rope. The rope is placed in Application.onBeforeRender,
    /// after every Update and LateUpdate has moved the boat and the view, so its hand end does not trail the camera.
    /// </summary>
    internal sealed class Runner : MonoBehaviour
    {
        internal static Transform Root { get; private set; }

        private void Awake()
        {
            Root = transform;
            Application.onBeforeRender += OnBeforeRender;
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
        }

        private void OnDestroy()
        {
            Application.onBeforeRender -= OnBeforeRender;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            Grip.ForceEnd();
            Tails.Clear();
            if (Root == transform) Root = null;
        }

        private void Update()
        {
            Grip.Tick();
            RopeTravel.Tick();
            Tails.Tick();
        }

        private static void OnBeforeRender()
        {
            Grip.Draw();
            Tails.Draw();
        }

        private static void OnActiveSceneChanged(Scene from, Scene to)
        {
            Grip.ForceEnd();
            Grip.ForgetPress();
            Grip.ForgetCastOff();
            RopeTravel.Clear();
            Tails.Clear();
        }
    }
}

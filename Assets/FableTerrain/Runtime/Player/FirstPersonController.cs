using UnityEngine;
using UnityEngine.InputSystem;

namespace FableTerrain
{
    /// <summary>
    /// Minimal first-person walker for terrain testing. WASD + mouse look,
    /// Space jump, Shift sprint. Click to capture the cursor, Escape to release.
    ///
    /// Spawning over streamed terrain: gravity stays off until a ground collider
    /// exists below the spawn point, then the player snaps onto the surface.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FirstPersonController : MonoBehaviour
    {
        public float walkSpeed = 6f;
        public float sprintSpeed = 12f;
        public float jumpHeight = 1.3f;
        public float gravity = -25f;
        public float lookSensitivity = 0.12f;

        CharacterController _controller;
        Transform _cameraTransform;
        float _yaw;
        float _pitch;
        float _verticalVelocity;
        bool _landed;

        void Awake()
        {
            _controller = GetComponent<CharacterController>();
            var cam = GetComponentInChildren<Camera>();
            _cameraTransform = cam != null ? cam.transform : transform;
            _yaw = transform.eulerAngles.y;
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard == null || mouse == null)
                return;

            HandleCursor(keyboard, mouse);
            if (Cursor.lockState == CursorLockMode.Locked)
                HandleLook(mouse);

            if (!_landed)
            {
                TrySnapToGround();
                return;
            }

            HandleMovement(keyboard);
        }

        void HandleCursor(Keyboard keyboard, Mouse mouse)
        {
            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else if (mouse.leftButton.wasPressedThisFrame && Cursor.lockState != CursorLockMode.Locked)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        void HandleLook(Mouse mouse)
        {
            Vector2 delta = mouse.delta.ReadValue();
            _yaw += delta.x * lookSensitivity;
            _pitch = Mathf.Clamp(_pitch - delta.y * lookSensitivity, -89f, 89f);
            transform.rotation = Quaternion.Euler(0f, _yaw, 0f);
            _cameraTransform.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
        }

        /// <summary>Wait for the terrain collider to stream in, then land on it.</summary>
        void TrySnapToGround()
        {
            if (Physics.Raycast(transform.position + Vector3.up * 200f, Vector3.down, out RaycastHit hit, 2000f))
            {
                _controller.enabled = false;
                transform.position = hit.point + Vector3.up * (_controller.height * 0.5f + 0.5f);
                _controller.enabled = true;
                _verticalVelocity = 0f;
                _landed = true;
            }
        }

        void HandleMovement(Keyboard keyboard)
        {
            Vector3 move = Vector3.zero;
            if (keyboard.wKey.isPressed) move += transform.forward;
            if (keyboard.sKey.isPressed) move -= transform.forward;
            if (keyboard.dKey.isPressed) move += transform.right;
            if (keyboard.aKey.isPressed) move -= transform.right;
            move = Vector3.ClampMagnitude(move, 1f);

            float speed = keyboard.leftShiftKey.isPressed ? sprintSpeed : walkSpeed;

            if (_controller.isGrounded)
            {
                _verticalVelocity = -2f; // keep pressed to the ground on slopes
                if (keyboard.spaceKey.wasPressedThisFrame)
                    _verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
            }
            else
            {
                _verticalVelocity += gravity * Time.deltaTime;
            }

            Vector3 velocity = move * speed + Vector3.up * _verticalVelocity;
            _controller.Move(velocity * Time.deltaTime);

            // Streamed world safety net: if the ground was despawned under us
            // somehow, fall back to spawn-landing mode instead of falling forever.
            if (transform.position.y < -1000f)
                _landed = false;
        }
    }
}

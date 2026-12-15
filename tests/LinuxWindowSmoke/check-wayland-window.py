"""Native Wayland protocol and optional EGL pixel smoke against a headless peer."""
import os
import socket
import subprocess
import sys
import tempfile

args = sys.argv[1:]
if args[0] == "--displays":
    _, fixture, *client = args
    for name, expectation in (("fixture-2x", "--display-second"), ("unplugged-output", "--display-missing")):
        server_socket, client_socket = socket.socketpair()
        with server_socket, client_socket, subprocess.Popen(
                [fixture, str(server_socket.fileno()), expectation], pass_fds=(server_socket.fileno(),)) as server:
            server_socket.close()
            try:
                env = dict(os.environ, WAYLAND_SOCKET=str(client_socket.fileno()))
                subprocess.run([*client, "--wayland-display", name], env=env,
                               pass_fds=(client_socket.fileno(),), check=True, timeout=12)
                if server.wait(timeout=5):
                    raise RuntimeError("Wayland output fixture failed")
            finally:
                if server.poll() is None:
                    server.terminate()
    sys.exit(0)
desktop_gl = args[0] in ("--gl", "--host-gl")
auto_vulkan = args[0] == "--host-auto-vk"
vulkan = args[0] == "--host-vk"
appearance = args[0] == "--appearance"
host_test = args[0] in ("--host", "--host-gl", "--host-vk", "--host-auto-vk", "--appearance")
clipboard = args[0] == "--clipboard"
ime = args[0] == "--ime"
typing = args[0] == "--typing"
fractional = args[0] in ("--fractional", "--fractional-vk")
fractional_vk = args[0] == "--fractional-vk"
scale = args[0] in ("--scale", "--scale-vk")
scale_vk = args[0] == "--scale-vk"
egl = args[0] == "--egl" or desktop_gl or host_test or clipboard or ime or scale or fractional or typing
if egl:
    args.pop(0)
fixture, *client = args
for missing_shell in ((False,) if egl else (False, True)):
    server_socket, client_socket = socket.socketpair()
    with server_socket, client_socket:
        server_args = [fixture, str(server_socket.fileno())]
        if egl:
            server_args.append("--appearance" if appearance else "--typing" if typing else "--fractional" if fractional else "--scale" if scale else "--ime" if ime else "--clipboard" if clipboard else "--host" if host_test else "--egl")
        if missing_shell:
            server_args.append("--no-shell")
        with subprocess.Popen(server_args, pass_fds=(server_socket.fileno(),)) as server:
            server_socket.close()
            try:
                env = dict(os.environ, WAYLAND_SOCKET=str(client_socket.fileno()))
                env.pop("DISPLAY", None)
                mode = ("--wayland-appearance" if appearance else "--wayland-typing" if typing else "--wayland-fractional-vk" if fractional_vk else "--wayland-fractional" if fractional else "--wayland-scale-vk" if scale_vk else "--wayland-scale" if scale else "--wayland-ime" if ime else "--wayland-clipboard" if clipboard else "--wayland-host-auto-vk" if auto_vulkan else "--wayland-host-vk" if vulkan else "--wayland-host-gl" if host_test and desktop_gl else "--wayland-host" if host_test else
                        "--wayland-gl-smoke" if desktop_gl else "--wayland-egl-smoke" if egl else
                        "--wayland-no-shell" if missing_shell else "--wayland-window-smoke")
                with tempfile.TemporaryDirectory(prefix="windengine-wayland-") as storage:
                    env.update(XDG_DATA_HOME=storage, XDG_CACHE_HOME=storage)
                    subprocess.run([*client, mode], env=env, pass_fds=(client_socket.fileno(),),
                                   timeout=12, check=True)
                if not missing_shell and server.wait(timeout=5):
                    raise RuntimeError("Wayland fixture failed")
            finally:
                if server.poll() is None:
                    server.terminate()

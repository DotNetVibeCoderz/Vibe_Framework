// Rustzor.Browser.WebXR — sessions, the viewer pose and each eye's view per frame.
export function install({ ops, dispatch, addHandle, getHandle, releaseHandle }) {
  ops["xr.supported"] = async ({ mode }) => (navigator.xr ? navigator.xr.isSessionSupported(mode) : false);
  ops["xr.start"] = async ({ mode, id, endId, features, gl: glHandle }) => {
    if (!navigator.xr) throw new Error("WebXR is not available");
    const session = await navigator.xr.requestSession(mode, { optionalFeatures: features });
    try {
      // A session gets no frames until it has a layer to show, so one that
      // only wants the pose gets a canvas of its own.
      const gl = glHandle ? getHandle(glHandle).gl : document.createElement("canvas").getContext("webgl2", { xrCompatible: true });
      if (!gl) throw new Error("WebXR needs WebGL 2");
      await gl.makeXRCompatible();
      const layer = new XRWebGLLayer(session, gl);
      await session.updateRenderState({ baseLayer: layer });
      const space = await session.requestReferenceSpace(mode === "inline" ? "viewer" : "local");
      const frame = (t, xrFrame) => {
        session.requestAnimationFrame(frame);
        const pose = xrFrame.getViewerPose(space);
        if (!pose) return;
        const p = pose.transform.position;
        const o = pose.transform.orientation;
        const payload = { x: p.x, y: p.y, z: p.z, qx: o.x, qy: o.y, qz: o.z, qw: o.w, t };
        // The headset's framebuffer is the target while C# draws this frame.
        gl.bindFramebuffer(gl.FRAMEBUFFER, layer.framebuffer);
        if (glHandle) {
          payload.views = pose.views.map((view) => {
            const v = layer.getViewport(view);
            return {
              eye: view.eye,
              projection: Array.from(view.projectionMatrix),
              view: Array.from(view.transform.inverse.matrix),
              viewport: [v.x, v.y, v.width, v.height],
            };
          });
        } else {
          gl.clearColor(0, 0, 0, 0);
          gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
        }
        dispatch(id, payload);
      };
      session.addEventListener("end", () => {
        gl.bindFramebuffer(gl.FRAMEBUFFER, null);
        dispatch(endId, null);
      });
      session.requestAnimationFrame(frame);
      return addHandle(session);
    } catch (e) {
      await session.end().catch(() => {});
      throw e;
    }
  };
  ops["xr.end"] = async ({ h }) => {
    const s = getHandle(h);
    releaseHandle(h);
    // The user may have ended it already from the headset.
    if (s) await s.end().catch(() => {});
    return true;
  };
}

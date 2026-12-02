// Draws a solid square on the canvas it is handed, in the colour it is sent.
let ctx;
onmessage = (e) => {
  if (e.data.canvas) ctx = e.data.canvas.getContext("2d");
  else {
    ctx.fillStyle = e.data.color;
    ctx.fillRect(0, 0, ctx.canvas.width, ctx.canvas.height);
  }
};

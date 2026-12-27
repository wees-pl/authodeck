// Loads the model file and reports progress from 0 to 1.
const BYTES = 3400000;
export async function loadModel(progress) {
  const r = await fetch('./ddj-flx4.glb'); if (!r.ok) throw new Error(`model ${r.status}`);
  const total = +r.headers.get('content-length') || BYTES, reader = r.body.getReader(), chunks = []; let n = 0;
  for (;;) { const { done, value } = await reader.read(); if (done) break; chunks.push(value); n += value.length; progress(Math.min(1, n / total)); }
  return new Blob(chunks).arrayBuffer();
}

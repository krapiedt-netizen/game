window.st = {
  save: (k, v) => { try { localStorage.setItem(k, v); } catch (e) { } },
  load: (k) => { try { return localStorage.getItem(k); } catch (e) { return null; } },
  download: (name, b64) => {
    const bytes = Uint8Array.from(atob(b64), c => c.charCodeAt(0));
    const url = URL.createObjectURL(new Blob([bytes], { type: 'application/octet-stream' }));
    const a = document.createElement('a'); a.href = url; a.download = name; document.body.appendChild(a); a.click();
    setTimeout(() => { URL.revokeObjectURL(url); a.remove(); }, 1000);
  },
  pickFile: () => new Promise(resolve => {
    const i = document.createElement('input'); i.type = 'file';
    i.onchange = () => {
      const f = i.files[0]; if (!f) return resolve(null);
      const r = new FileReader();
      r.onload = () => { const u = new Uint8Array(r.result); let s = ''; for (let k = 0; k < u.length; k++) s += String.fromCharCode(u[k]); resolve(btoa(s)); };
      r.readAsArrayBuffer(f);
    };
    i.click();
  }),
  onHidden: (ref) => {
    document.addEventListener('visibilitychange', () => { if (document.hidden) ref.invokeMethodAsync('OnHidden'); });
    window.addEventListener('pagehide', () => ref.invokeMethodAsync('OnHidden'));
  }
};

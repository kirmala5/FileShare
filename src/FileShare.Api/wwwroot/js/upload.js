if (requireAuth()) {
  const MAX = 100 * 1024 * 1024, PARALLEL = 3;
  const $ = id => document.getElementById(id);
  const drop = $('drop'), queue = $('queue');

  ['dragenter', 'dragover'].forEach(ev => drop.addEventListener(ev, e => { e.preventDefault(); drop.classList.add('over'); }));
  ['dragleave', 'drop'].forEach(ev => drop.addEventListener(ev, e => { e.preventDefault(); drop.classList.remove('over'); }));
  drop.addEventListener('drop', e => start([...e.dataTransfer.files]));
  $('picker').addEventListener('change', e => { start([...e.target.files]); e.target.value = ''; });

  function start(files) {
    const jobs = files.map(file => {
      const row = document.createElement('div');
      row.className = 'upl';
      row.innerHTML = `<div class="row between"><span>${esc(file.name)} <span class="muted">(${fmtSize(file.size)})</span></span><span class="status muted">ожидание…</span></div><div class="progress"><div></div></div>`;
      queue.prepend(row);
      return { file, row };
    });
    // До PARALLEL файлов загружаются одновременно
    let i = 0;
    const worker = async () => { while (i < jobs.length) await upload(jobs[i++]); };
    for (let k = 0; k < Math.min(PARALLEL, jobs.length); k++) worker();
  }

  function upload({ file, row }) {
    const bar = row.querySelector('.progress'), fill = bar.firstElementChild, status = row.querySelector('.status');
    const fail = text => { bar.classList.add('fail'); status.textContent = text; status.style.color = 'var(--danger)'; };
    if (file.size > MAX) { fail('больше 100 МБ'); return Promise.resolve(); }

    return new Promise(resolve => {
      const xhr = new XMLHttpRequest();
      xhr.open('POST', '/api/files');
      xhr.setRequestHeader('Authorization', 'Bearer ' + Auth.token);
      xhr.upload.onprogress = e => {
        if (!e.lengthComputable) return;
        const p = Math.round(e.loaded / e.total * 100);
        fill.style.width = p + '%'; status.textContent = p + '%';
      };
      xhr.onload = () => {
        if (xhr.status === 201) {
          fill.style.width = '100%'; bar.classList.add('done');
          const f = JSON.parse(xhr.responseText);
          status.innerHTML = `готово · <a href="/files/${f.id}">открыть</a>`;
        } else {
          let msg = 'Ошибка ' + xhr.status;
          try { const j = JSON.parse(xhr.responseText); msg = j.detail || j.title || msg; } catch { }
          if (xhr.status === 401) { Auth.clear(); location.href = '/login'; }
          fail(msg);
        }
        resolve();
      };
      xhr.onerror = () => { fail('сетевая ошибка'); resolve(); };
      const fd = new FormData();
      fd.append('file', file);
      xhr.send(fd);
    });
  }
}

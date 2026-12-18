if (requireAuth()) {
  const id = document.getElementById('page').dataset.id;
  const $ = i => document.getElementById(i);
  let file = null;

  async function load() {
    try {
      file = await api('/api/files/' + id);
    } catch (e) { return showMsg(e.message === 'Ошибка 404' ? 'Файл не найден' : e.message); }

    $('content').hidden = $('shareCard').hidden = $('logCard').hidden = false;
    $('name').textContent = file.name;
    $('meta').innerHTML = `
      <dt>Размер</dt><dd>${fmtSize(file.size)} (${file.size} байт)</dd>
      <dt>MIME-тип</dt><dd>${esc(file.mimeType)}</dd>
      <dt>SHA-256</dt><dd><code>${esc(file.sha256)}</code></dd>
      <dt>Загружен</dt><dd>${fmtDate(file.uploadedAt)}</dd>
      <dt>Доступ</dt><dd>${file.isPublic ? 'по публичной ссылке' : 'только владелец'}</dd>`;

    // Превью изображений
    $('preview').innerHTML = '';
    if (file.mimeType.startsWith('image/')) {
      const res = await fetch('/api/files/' + id + '/download', { headers: { Authorization: 'Bearer ' + Auth.token } });
      if (res.ok) {
        const img = document.createElement('img');
        img.src = URL.createObjectURL(await res.blob()); img.alt = file.name;
        $('preview').appendChild(img);
      }
    }

    $('links').innerHTML = file.shareLinks.length ? file.shareLinks.map(l => {
      const url = location.origin + '/share/' + l.token;
      return `<tr>
        <td><a href="${esc(url)}" target="_blank">${esc(url)}</a></td>
        <td>${l.expiresAt ? fmtDate(l.expiresAt) : 'без срока'}</td>
        <td>${l.downloadCount}${l.maxDownloads ? ' / ' + l.maxDownloads : ''}</td>
        <td>${l.isActive ? '<span class="badge green">активна</span>' : '<span class="badge red">неактивна</span>'}</td>
      </tr>`;
    }).join('') : '<tr><td colspan="4" class="muted">Публичных ссылок нет</td></tr>';

    const log = await api('/api/files/' + id + '/downloads');
    $('log').innerHTML = log.length ? log.map(l => `<tr>
      <td>${fmtDate(l.downloadedAt)}</td><td>${esc(l.username || 'аноним')}</td>
      <td>${esc(l.ipAddress)}</td><td>${l.viaShareLink ? 'по ссылке' : 'владелец'}</td></tr>`).join('')
      : '<tr><td colspan="4" class="muted">Скачиваний не было</td></tr>';
  }

  $('btnDownload').onclick = () => downloadAuth('/api/files/' + id + '/download', file.name).catch(e => showMsg(e.message));

  $('btnRename').onclick = async () => {
    const name = prompt('Новое имя файла:', file.name);
    if (!name || name === file.name) return;
    try { await api('/api/files/' + id, { method: 'PATCH', json: { name } }); showMsg('Переименовано', true); load(); }
    catch (e) { showMsg(e.message); }
  };

  $('btnDelete').onclick = async () => {
    if (!confirm('Удалить файл?')) return;
    try { await api('/api/files/' + id, { method: 'DELETE' }); location.href = '/files'; }
    catch (e) { showMsg(e.message); }
  };

  $('shareForm').addEventListener('submit', async e => {
    e.preventDefault();
    const f = e.target;
    const body = {
      expiresInMinutes: f.minutes.value ? parseInt(f.minutes.value, 10) : null,
      maxDownloads: f.max.value ? parseInt(f.max.value, 10) : null
    };
    try { await api('/api/files/' + id + '/share', { method: 'POST', json: body }); showMsg('Ссылка создана', true); load(); }
    catch (err) { showMsg(err.message); }
  });

  $('btnRevoke').onclick = async () => {
    try { await api('/api/files/' + id + '/share', { method: 'DELETE' }); showMsg('Ссылки отозваны', true); load(); }
    catch (e) { showMsg(e.message); }
  };

  load();
}

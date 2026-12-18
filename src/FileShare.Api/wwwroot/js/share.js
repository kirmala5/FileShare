(async () => {
  const token = document.getElementById('page').dataset.token;
  try {
    const res = await fetch('/api/share/' + encodeURIComponent(token) + '/info');
    if (res.status === 404) return showMsg('Ссылка не найдена.');
    if (!res.ok) return showMsg(await errorMessage(res));
    const i = await res.json();
    document.getElementById('name').textContent = i.name;
    document.getElementById('details').textContent =
      fmtSize(i.size) + (i.expiresAt ? ' · доступно до ' + fmtDate(i.expiresAt) : '') +
      (i.remainingDownloads != null ? ' · осталось скачиваний: ' + i.remainingDownloads : '');
    // Публичная ссылка не требует авторизации — обычный переход по URL
    document.getElementById('btn').href = '/api/share/' + encodeURIComponent(token);
    document.getElementById('info').hidden = false;
  } catch (e) { showMsg(e.message); }
})();

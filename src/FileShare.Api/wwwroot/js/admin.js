if (requireAuth()) {
  const $ = i => document.getElementById(i);
  if (Auth.role !== 'Admin') { showMsg('Доступ только для администратора.'); }
  else {
    async function load() {
      try {
        const s = await api('/api/admin/stats');
        const items = [
          ['Пользователей', s.users], ['Заблокировано', s.blockedUsers], ['Файлов', s.files],
          ['Занято', fmtSize(s.totalSize)], ['Активных ссылок', s.activeShareLinks],
          ['Скачиваний всего', s.totalDownloads], ['За 24 часа', s.downloadsLast24h]
        ];
        $('stats').innerHTML = items.map(([k, v]) => `<div class="stat"><b>${v}</b><span>${k}</span></div>`).join('');

        const users = await api('/api/admin/users');
        $('users').innerHTML = users.map(u => `<tr>
          <td>${esc(u.username)}</td><td>${esc(u.role)}</td><td>${u.filesCount}</td>
          <td>${fmtSize(u.totalSize)}</td><td>${fmtDate(u.createdAt)}</td>
          <td>${u.isBlocked ? '<span class="badge red">заблокирован</span>' : '<span class="badge green">активен</span>'}</td>
          <td>${u.username === Auth.username ? '' :
            `<button class="btn small" data-act="${u.isBlocked ? 'unblock' : 'block'}" data-id="${u.id}">${u.isBlocked ? 'Разблокировать' : 'Заблокировать'}</button>`}</td>
        </tr>`).join('');
      } catch (e) { showMsg(e.message); }
    }

    $('users').addEventListener('click', async e => {
      const { act, id } = e.target.dataset;
      if (!act) return;
      try { await api(`/api/admin/users/${id}/${act}`, { method: 'POST' }); load(); }
      catch (err) { showMsg(err.message); }
    });

    $('btnCleanup').onclick = async () => {
      try {
        const r = await api('/api/admin/cleanup', { method: 'POST' });
        showMsg(`Очистка выполнена: ссылок ${r.expiredLinksRemoved}, файлов по истёкшим ссылкам ${r.filesDeletedByExpiredLinks}, ` +
          `мягко удалённых ${r.softDeletedPurged}, записей без файла ${r.dbRecordsWithoutFile}, ` +
          `файлов без записи ${r.filesWithoutDbRecord}, временных ${r.tempFilesRemoved}`, true);
        load();
      } catch (e) { showMsg(e.message); }
    };

    load();
  }
}

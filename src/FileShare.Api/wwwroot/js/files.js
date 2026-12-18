if (requireAuth()) {
  const state = { page: 1, pageSize: 10 };
  const $ = id => document.getElementById(id);

  async function load() {
    const q = new URLSearchParams({
      page: state.page, pageSize: state.pageSize,
      sort: $('sort').value, desc: $('order').value, search: $('search').value.trim()
    });
    try {
      const r = await api('/api/files?' + q);
      $('rows').innerHTML = r.items.length ? r.items.map(f => `
        <tr>
          <td><a href="/files/${f.id}">${esc(f.name)}</a></td>
          <td>${fmtSize(f.size)}</td>
          <td>${fmtDate(f.uploadedAt)}</td>
          <td>${f.isPublic ? '<span class="badge green">по ссылке</span>' : '<span class="badge">приватный</span>'}</td>
          <td>
            <button class="btn small" data-dl="${f.id}" data-name="${esc(f.name)}">Скачать</button>
            <button class="btn small danger" data-del="${f.id}">Удалить</button>
          </td>
        </tr>`).join('') : '<tr><td colspan="5" class="muted">Файлов пока нет</td></tr>';
      const pages = Math.max(1, Math.ceil(r.total / r.pageSize));
      $('total').textContent = 'Всего: ' + r.total;
      $('pageInfo').textContent = r.page + ' / ' + pages;
      $('prev').disabled = r.page <= 1;
      $('next').disabled = r.page >= pages;
      showMsg('');
    } catch (e) { showMsg(e.message); }
  }

  $('searchForm').addEventListener('submit', e => { e.preventDefault(); state.page = 1; load(); });
  $('sort').onchange = $('order').onchange = () => { state.page = 1; load(); };
  $('prev').onclick = () => { state.page--; load(); };
  $('next').onclick = () => { state.page++; load(); };

  $('rows').addEventListener('click', async e => {
    const dl = e.target.dataset.dl, del = e.target.dataset.del;
    try {
      if (dl) await downloadAuth('/api/files/' + dl + '/download', e.target.dataset.name);
      if (del && confirm('Удалить файл?')) { await api('/api/files/' + del, { method: 'DELETE' }); load(); }
    } catch (err) { showMsg(err.message); }
  });

  load();
}

document.getElementById('form').addEventListener('submit', async e => {
  e.preventDefault();
  const f = e.target;
  if (f.password.value !== f.password2.value) return showMsg('Пароли не совпадают');
  try {
    await api('/api/auth/register', { method: 'POST', json: { username: f.username.value, password: f.password.value } });
    const login = await api('/api/auth/login', { method: 'POST', json: { username: f.username.value, password: f.password.value } });
    Auth.set(login);
    location.href = '/files';
  } catch (err) { showMsg(err.message); }
});

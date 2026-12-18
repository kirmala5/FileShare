document.getElementById('form').addEventListener('submit', async e => {
  e.preventDefault();
  const f = e.target;
  try {
    const res = await fetch('/api/auth/login', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ username: f.username.value, password: f.password.value })
    });
    if (!res.ok) return showMsg(await errorMessage(res));
    Auth.set(await res.json());
    location.href = '/files';
  } catch (err) { showMsg(err.message); }
});

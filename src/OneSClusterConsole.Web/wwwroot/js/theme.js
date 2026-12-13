'use strict';
// Тема до первой отрисовки: выбор пользователя из localStorage, иначе по умолчанию тёмная.
(function () {
  let theme = 'dark';
  try {
    const saved = JSON.parse(localStorage.getItem('ui:theme'));
    if (saved === 'dark' || saved === 'light') theme = saved;
  } catch { /* приватный режим или пусто */ }
  document.documentElement.dataset.theme = theme;
})();

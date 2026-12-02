const controls = document.querySelector('.preview-controls');
const previews = document.querySelectorAll('[data-preview]');

if (controls && previews.length > 1) {
  controls.hidden = false;
  controls.addEventListener('click', event => {
    const button = event.target.closest('button[data-view]');
    if (!button || button.getAttribute('aria-pressed') === 'true') return;
    const selection = button.dataset.view;
    for (const option of controls.querySelectorAll('button[data-view]')) {
      option.setAttribute('aria-pressed', String(option === button));
    }
    for (const image of previews) {
      const current = image.dataset.preview === selection;
      image.hidden = !current;
      image.classList.toggle('is-current', current);
    }
  });
}

(function () {
  if (window.lucide) window.lucide.createIcons();

  var toggle = document.querySelector('[data-nav-toggle]');
  var nav = document.querySelector('[data-nav]');
  if (toggle && nav) {
    toggle.addEventListener('click', function () {
      var open = nav.classList.toggle('open');
      toggle.setAttribute('aria-expanded', open ? 'true' : 'false');
    });
  }

  document.querySelectorAll('form').forEach(function (form) {
    form.addEventListener('submit', function (e) {
      if (e.defaultPrevented) return;
      var btn = e.submitter || form.querySelector('[data-busy-text]');
      if (btn && btn.hasAttribute('data-busy-text')) {
        setTimeout(function () { btn.setAttribute('disabled', 'disabled'); }, 0);
        btn.innerHTML = '<span class="loading"><i></i><i></i><i></i></span> ' + btn.getAttribute('data-busy-text');
      }
    });
  });

  document.querySelectorAll('[data-confirm]').forEach(function (el) {
    el.addEventListener('submit', function (e) {
      if (!window.confirm(el.getAttribute('data-confirm'))) e.preventDefault();
    });
  });

  document.querySelectorAll('[data-print]').forEach(function (btn) {
    btn.addEventListener('click', function () { window.print(); });
  });

  var form = document.querySelector('[data-order-form]');
  if (!form) return;
  var peso = new Intl.NumberFormat('en-PH', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  var money = function (v) { return '₱' + peso.format(v); };
  var body = form.querySelector('[data-rows]');
  var template = form.querySelector('[data-row-template]');
  var addBtn = form.querySelector('[data-add-row]');
  var totalCell = form.querySelector('[data-total]');

  function refresh() {
    var total = 0;
    body.querySelectorAll('[data-row]').forEach(function (row, i) {
      row.querySelector('[data-row-no]').textContent = i + 1;
      var select = row.querySelector('[data-product]');
      var opt = select.options[select.selectedIndex];
      var qtyInput = row.querySelector('[data-qty]');
      var qty = Math.max(0, parseInt(qtyInput.value, 10) || 0);
      var note = row.querySelector('[data-note]');
      note.className = 'stock-note';
      if (!opt || opt.value === '0') {
        row.querySelector('td[data-price]').textContent = '-';
        row.querySelector('[data-subtotal]').textContent = '-';
        note.textContent = '';
        return;
      }
      var price = parseFloat(opt.getAttribute('data-price')) || 0;
      var stock = parseInt(opt.getAttribute('data-stock'), 10) || 0;
      var low = parseInt(opt.getAttribute('data-low'), 10) || 0;
      row.querySelector('td[data-price]').textContent = money(price);
      row.querySelector('[data-subtotal]').textContent = money(price * qty);
      total += price * qty;
      if (stock <= 0) { note.textContent = 'Stock out, order will wait in line for restock'; note.classList.add('is-out'); }
      else if (qty > stock) { note.textContent = 'Only ' + stock + ' left, order may wait in line'; note.classList.add('is-low'); }
      else if (stock <= low) { note.textContent = 'Last stock · ' + stock + ' left'; note.classList.add('is-low'); }
      else { note.textContent = stock + ' in stock'; }
    });
    totalCell.textContent = money(total);
  }

  body.addEventListener('change', refresh);
  body.addEventListener('input', refresh);
  body.addEventListener('click', function (e) {
    var btn = e.target.closest('[data-remove-row]');
    if (!btn) return;
    var rows = body.querySelectorAll('[data-row]');
    var row = btn.closest('[data-row]');
    if (rows.length > 1) row.remove();
    else { row.querySelector('[data-product]').value = '0'; row.querySelector('[data-qty]').value = '1'; }
    refresh();
  });
  addBtn.addEventListener('click', function () {
    var next = parseInt(addBtn.getAttribute('data-next-index'), 10) || 0;
    addBtn.setAttribute('data-next-index', next + 1);
    var html = template.innerHTML.replace(/__i__/g, String(next));
    body.insertAdjacentHTML('beforeend', html);
    if (window.lucide) window.lucide.createIcons();
    refresh();
    var rows = body.querySelectorAll('[data-product]');
    rows[rows.length - 1].focus();
  });
  refresh();
})();

(function () {
  var STORE = 'keep-scroll';
  var page = document.body.getAttribute('data-scroll-key') || location.pathname;

  function remember() {
    try { sessionStorage.setItem(STORE, JSON.stringify({ page: page, y: window.scrollY, at: Date.now() })); } catch (err) { }
  }

  document.addEventListener('submit', function (e) {
    if (!e.defaultPrevented && !e.target.hasAttribute('target')) remember();
  });

  document.addEventListener('click', function (e) {
    var a = e.target.closest ? e.target.closest('a[href]') : null;
    if (!a || e.defaultPrevented || a.target === '_blank' || a.hasAttribute('download')) return;
    if (a.origin !== location.origin || a.getAttribute('href').charAt(0) === '#') return;
    remember();
  });

  var saved = null;
  try { saved = JSON.parse(sessionStorage.getItem(STORE) || 'null'); sessionStorage.removeItem(STORE); } catch (err) { }
  if (!saved || saved.page !== page || Date.now() - saved.at > 15000 || location.hash || saved.y < 1) return;

  if ('scrollRestoration' in history) history.scrollRestoration = 'manual';
  function restore() { window.scrollTo({ top: saved.y, left: 0, behavior: 'instant' }); }
  restore();
  window.addEventListener('load', restore);

  var alerts = document.querySelectorAll('.alert');
  if (alerts.length === 0) return;
  var tray = document.createElement('div');
  tray.className = 'toast-tray';
  alerts.forEach(function (al) { tray.appendChild(al); });
  document.body.appendChild(tray);
  setTimeout(function () { tray.classList.add('is-leaving'); }, 4500);
  setTimeout(function () { tray.remove(); }, 5000);
  tray.addEventListener('click', function () { tray.remove(); });
})();

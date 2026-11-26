// Receipt page (ใบเสร็จรับเงิน): every field of the form is written onto both copies of the A4 sheet as you type;
// the sheet is what prints. Nothing is sent to the server.
import { $, $$ } from './core/dom.js';
import { bahtText } from './core/baht.js';

const longDate = value => value
  ? new Intl.DateTimeFormat('th-TH', { day: 'numeric', month: 'long', year: 'numeric' }).format(new Date(`${value}T00:00:00`))
  : '';
const amountText = value => value === '' || Number.isNaN(Number(value))
  ? ''
  : new Intl.NumberFormat('th-TH', { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(Number(value));
const FORMAT = { date: longDate, from: longDate, to: longDate, amount: amountText };
const MIN_PT = 9;

/** A long value shrinks (down to 9pt) instead of running off its dotted line. */
function fit(element) {
  element.style.fontSize = '';
  let size = 14;
  const room = element.parentElement.clientWidth - 6;
  while (element.scrollWidth > room && size > MIN_PT) {
    size -= 0.5;
    element.style.fontSize = `${size}pt`;
  }
}

export function initReceipt(form) {
  const sheet = $('.receipt-sheet');
  const frame = $('.receipt-frame');
  const { amount, amount_words: words } = form.elements;
  // The amount in words follows the amount until someone types their own wording.
  let ownWords = false;

  function render() {
    if (!ownWords) words.value = amount.value.trim() === '' ? '' : bahtText(amount.value);
    for (const element of $$('[data-receipt]', sheet)) {
      const name = element.dataset.receipt;
      const value = form.elements[name]?.value.trim() ?? '';
      element.textContent = (FORMAT[name] ?? String)(value);
      fit(element);
    }
    sheet.dataset.copies = form.elements.two_copies.checked ? '2' : '1';
  }

  form.addEventListener('input', event => {
    if (event.target === words) ownWords = words.value.trim() !== '';
    render();
  });
  form.addEventListener('change', render);

  $('[data-action="receipt-print"]').addEventListener('click', () => {
    render();
    window.print();
  });
  $('[data-action="receipt-clear"]').addEventListener('click', () => {
    for (const field of form.elements) {
      if (field.matches('input:not([type="checkbox"])')) field.value = field.dataset.today ?? '';
    }
    ownWords = false;
    render();
    form.elements.received_from.focus();
  });

  const scale = () => frame.style.setProperty('--receipt-scale', String(frame.clientWidth / sheet.offsetWidth));
  new ResizeObserver(scale).observe(frame);
  scale();
  // The receipt font may arrive after the first paint; fit the values again with its real widths.
  document.fonts?.ready.then(render);
  render();
}

// Thai words for an amount of baht, as written on receipts (Excel's BAHTTEXT):
// 1500 → หนึ่งพันห้าร้อยบาทถ้วน, 21.5 → ยี่สิบเอ็ดบาทห้าสิบสตางค์. Always Thai: it is the receipt's content, not UI text.
const DIGITS = ['', 'หนึ่ง', 'สอง', 'สาม', 'สี่', 'ห้า', 'หก', 'เจ็ด', 'แปด', 'เก้า'];
const PLACES = ['', 'สิบ', 'ร้อย', 'พัน', 'หมื่น', 'แสน'];

/** Words for 1 ≤ n < 1 000 000. */
function group(n) {
  const digits = String(n);
  let words = '';
  for (let i = 0; i < digits.length; i++) {
    const digit = Number(digits[i]);
    const place = digits.length - 1 - i;
    if (!digit) continue;
    if (place === 0 && digit === 1 && digits.length > 1) words += 'เอ็ด';
    else if (place === 1 && digit === 2) words += 'ยี่';
    else if (!(place === 1 && digit === 1)) words += DIGITS[digit];
    words += PLACES[place];
  }
  return words;
}

/** Words for a whole number ≥ 1, in groups of six digits joined by ล้าน. */
function integer(n) {
  const millions = Math.floor(n / 1_000_000);
  const rest = n % 1_000_000;
  return (millions ? `${integer(millions)}ล้าน` : '') + (rest ? group(rest) : '');
}

export function bahtText(amount) {
  const satang = Math.round(Math.abs(Number(amount) || 0) * 100);
  const baht = Math.floor(satang / 100);
  const cents = satang % 100;
  if (!baht && !cents) return 'ศูนย์บาทถ้วน';
  return (baht ? `${integer(baht)}บาท` : '') + (cents ? `${integer(cents)}สตางค์` : 'ถ้วน');
}

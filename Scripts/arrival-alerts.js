// Advance alerts for booked guests: which bookings check in from today to ALERT_DAYS ahead, and browser pop-ups
// (Notification API) for them while the dashboard is open. Only stay ids and dates are remembered on the device.
import { isShortStay, iso, nights, shortEnd } from './core/format.js';
import { t } from './core/i18n.js';

export const ALERT_DAYS = 3;
const SEEN_KEY = 'arrival-alerts-seen';
// More new arrivals than this at once become one summary pop-up instead of one each.
const MAX_SINGLE = 3;

export const shiftDay = (day, n) => {
  const date = new Date(`${day}T00:00:00`);
  date.setDate(date.getDate() + n);
  return iso(date);
};

export const daysUntil = (today, day) => Math.round((new Date(`${day}T00:00:00`) - new Date(`${today}T00:00:00`)) / 86400000);

export const dayLabel = (today, day) => {
  const n = daysUntil(today, day);
  return n === 0 ? t('ui.alerts.today') : n === 1 ? t('ui.alerts.tomorrow') : t('ui.alerts.in_days', { n });
};

/** Bookings still waiting to check in whose check-in date is today … today + ALERT_DAYS, earliest first. */
export function upcomingArrivals({ today, stays }) {
  const last = shiftDay(today, ALERT_DAYS);
  return stays
    .filter(s => Number(s.status) === 0 && s.check_in_date >= today && s.check_in_date <= last)
    .sort((a, b) => a.check_in_date.localeCompare(b.check_in_date)
      || String(a.room_name).localeCompare(String(b.room_name), 'th', { numeric: true }));
}

const supported = () => 'Notification' in window && window.isSecureContext;

/** 'unsupported' (no API or plain HTTP), or the browser's 'default' / 'granted' / 'denied'. */
export const popupState = () => (supported() ? Notification.permission : 'unsupported');

export async function enablePopups() {
  if (!supported()) return 'unsupported';
  return Notification.requestPermission();
}

function readSeen(key = SEEN_KEY) {
  try {
    return new Set(JSON.parse(localStorage.getItem(key) || '[]'));
  } catch {
    return new Set();
  }
}

function writeSeen(seen, key = SEEN_KEY) {
  try {
    localStorage.setItem(key, JSON.stringify([...seen]));
  } catch {
    // Storage blocked: pop-ups may repeat after a reload, nothing else breaks.
  }
}

function popup(title, body, tag, onClick) {
  try {
    const notification = new Notification(title, { body, tag, icon: '/images/logo_square.webp', lang: document.documentElement.lang });
    notification.onclick = () => {
      window.focus();
      notification.close();
      onClick();
    };
  } catch {
    // Some mobile browsers only allow notifications from a service worker; the bell still shows everything.
  }
}

/**
 * Pops up each booking once when it first enters the window and once more on its check-in day.
 * Seen keys are "<stay id>:<soon|today>"; keys of bookings that left the window are dropped.
 */
export function notifyArrivals(arrivals, today, onClick) {
  if (popupState() !== 'granted') return;
  const seen = readSeen();
  const keys = new Map(arrivals.map(s => [`${s.id}:${s.check_in_date === today ? 'today' : 'soon'}`, s]));
  const fresh = [...keys].filter(([key]) => !seen.has(key)).map(([, s]) => s);
  if (fresh.length > MAX_SINGLE) {
    popup(t('ui.alerts.popup_summary_title', { n: fresh.length }), t('ui.alerts.popup_summary_body', { days: ALERT_DAYS }), 'arrivals-summary', onClick);
  } else {
    for (const s of fresh) {
      const details = [
        t('ui.room_label', { name: s.room_name }),
        isShortStay(s) ? t('ui.short.window', { start: s.start_time, end: shortEnd(s) }) : t('ui.nights_count', { n: nights(s.check_in_date, s.check_out_date) }),
        t('ui.guests_count', { n: s.guests }),
        !s.id_verified ? t('ui.flag.id_pending') : '',
        Number(s.pet_count) > 0 ? t('ui.alerts.pets', { n: s.pet_count, type: s.pet_type || '' }) : '',
      ].filter(Boolean).join(' · ');
      popup(t('ui.alerts.popup_title', { day: dayLabel(today, s.check_in_date) }), `${s.guest_name}\n${details}`, `arrival-${s.id}`, onClick);
    }
  }
  const ids = new Set(arrivals.map(s => s.id));
  writeSeen(new Set([...seen, ...keys.keys()].filter(key => ids.has(key.split(':')[0]))));
}

const MESSAGES_SEEN_KEY = 'message-alerts-seen';

/**
 * Admins: pops up each new "บอกเราหน่อย" message once (a summary when more than MAX_SINGLE arrive together). Only
 * message ids are remembered; ids of messages no longer new are dropped.
 */
export function notifyMessages(messages, onClick) {
  if (popupState() !== 'granted') return;
  const seen = readSeen(MESSAGES_SEEN_KEY);
  const fresh = messages.filter(x => !seen.has(x.id));
  if (fresh.length > MAX_SINGLE) {
    popup(t('ui.alerts.popup_messages_title', { n: fresh.length }), t('ui.alerts.popup_messages_body'), 'messages-summary', onClick);
  } else {
    for (const x of fresh) {
      const text = x.message.length > 120 ? `${x.message.slice(0, 120)}…` : x.message;
      popup(t('ui.alerts.popup_message_title'), `${x.user_name}: ${text}`, `message-${x.id}`, onClick);
    }
  }
  writeSeen(new Set(messages.map(x => x.id)), MESSAGES_SEEN_KEY);
}

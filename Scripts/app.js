import { api } from './core/api.js';
import { barChart, chartLegend, chartTable } from './core/charts.js';
import { $, $$, escapeHtml as h, formObject, toast } from './core/dom.js';
import { fileSize, isShortStay, iso, longDate, money, monthTitle, nights, number, shortDate, shortEnd, shortHours, stayNights, thaiDate } from './core/format.js';
import { t } from './core/i18n.js';
import { icon } from './core/icons.js';
import { initPreferences } from './core/preferences.js';
import { bindRowNavigation, columnMenuItems, highlight, renderTable, saveColumns, tableState, toggleSort } from './core/table.js';
import { shrinkImage } from './core/image.js';
import { initTheme } from './core/theme.js';
import { button, closeDropdownMenu, emptyState, menuTriggerButton, openDropdownMenu, pill, selectTab, setButtonLoading } from './core/ui.js';
import { initReceipt } from './receipt.js';
import { initNoEmoji } from './core/no-emoji.js';
import { ALERT_DAYS, dayLabel, daysUntil, enablePopups, notifyArrivals, notifyMessages, popupState, shiftDay, upcomingArrivals } from './arrival-alerts.js';

initTheme();
initPreferences();
initNoEmoji();
bindRowNavigation();
if ($('#receipt-form')) initReceipt($('#receipt-form'));

document.addEventListener('click', event => {
  if (event.target.closest('[data-print]')) window.print();
  const toggle = event.target.closest('[data-password-toggle]');
  if (!toggle) return;
  const input = document.getElementById(toggle.getAttribute('aria-controls'));
  const show = input.type === 'password';
  input.type = show ? 'text' : 'password';
  toggle.setAttribute('aria-pressed', String(show));
});

if ($('#app')) {
  const role = $('#app').dataset.role;
  const canBook = role === 'admin' || role === 'front_desk';
  const canManageRooms = canBook;
  const isAdmin = role === 'admin';
  const canCheckout = canBook || role === 'housekeeping';
  const state = {
    me: $('#app').dataset.userId,
    data: null,
    page: 'today',
    bookingView: 'calendar',
    calendar: new Date(),
    selectedDay: null,
    roomState: '',
    roomZone: '',
    files: [],
    fileIndex: 0,
    tables: {
      bookings: tableState('bookings', { sort: 'check_in', dir: 'desc' }),
      day: tableState('day', { sort: 'room' }),
      guests: tableState('guests', { sort: 'latest', dir: 'desc' }),
      rooms: tableState('rooms'),
      zones: tableState('zones', { sort: 'order' }),
      users: tableState('users', { sort: 'name' }),
      types: tableState('types', { sort: 'order' }),
    },
  };

  const pages = {
    today: ['ui.nav.today', 'ui.nav.group.daily'],
    'room-map': ['ui.nav.room_map', 'ui.nav.group.daily'],
    bookings: ['ui.nav.bookings', 'ui.nav.group.daily'],
    guests: ['ui.nav.guests', 'ui.nav.group.records'],
    dashboard: ['ui.nav.reports', 'ui.nav.group.records'],
    rooms: ['ui.nav.rooms', 'ui.nav.group.records'],
    users: ['ui.nav.users', 'ui.nav.group.records'],
    feedback: ['ui.nav.feedback', 'ui.nav.group.records'],
    suggest: ['ui.nav.suggest', 'ui.nav.group.records'],
    help: ['ui.nav.help', 'ui.nav.group.help'],
  };
  // The guide topic for each page, so the "?" button opens the part about what is on screen.
  const HELP_TOPICS = { today: 'today', 'room-map': 'room-map', bookings: 'bookings', guests: 'guests', dashboard: 'reports', rooms: 'rooms', users: 'users', feedback: 'feedback', suggest: 'suggest' };

  const STATUS = [
    { tone: 'info', icon: 'clock', label: t('ui.status.booked'), short: t('ui.status.booked_short') },
    { tone: 'primary', icon: 'bed', label: t('ui.status.in_house'), short: t('ui.status.in_house_short') },
    { tone: 'neutral', icon: 'check', label: t('ui.status.checked_out'), short: t('ui.status.checked_out_short') },
  ];
  const ROOM_STATES = {
    vacant: { tone: 'success', icon: 'vacant', label: t('ui.room_state.vacant') },
    arriving: { tone: 'info', icon: 'arrive', label: t('ui.room_state.arriving') },
    occupied: { tone: 'primary', icon: 'bed', label: t('ui.room_state.occupied') },
    short: { tone: 'violet', icon: 'clock', label: t('ui.room_state.short') },
    departing: { tone: 'warning', icon: 'depart', label: t('ui.room_state.departing') },
  };

  const bool = v => v === true || v === 1 || v === '1';
  const statusPill = status => pill(STATUS[Number(status)].tone, STATUS[Number(status)].icon, STATUS[Number(status)].label);
  const activeStays = () => state.data.stays.filter(s => Number(s.status) === 1);
  const depositDue = s => canBook && !s.deposit_paid && Number(s.deposit_amount_satang) > 0;
  const depositButton = (s, variant = 'secondary') => button({ label: t('ui.deposit.mark_paid'), variant, size: 'sm', iconName: 'wallet', attributes: { 'data-action': 'deposit-paid', 'data-id': s.id } });
  const balanceOf = s => Math.max(0, Number(s.total_amount_satang || 0) - (s.deposit_paid ? Number(s.deposit_amount_satang || 0) : 0));
  const attachmentsOf = stayIds => (state.data.attachments || []).filter(file => stayIds.includes(file.stay_id));
  const isImage = file => String(file.mime_type).startsWith('image/');
  // "2 คืน" for an overnight stay, "ชั่วคราว 14:00–16:00" for a short stay.
  const shortWindow = s => t('ui.short.window', { start: s.start_time || '', end: shortEnd(s) });
  const stayLength = s => (isShortStay(s) ? shortWindow(s) : t('ui.nights_count', { n: nights(s.check_in_date, s.check_out_date) }));
  const SHORT_PRICE = Number($('#app')?.dataset.shortPrice || 200);
  const SHORT_HOURS = Number($('#app')?.dataset.shortHours || 2);
  const nowTime = () => {
    const d = new Date();
    return `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`;
  };

  function roomStatus(room) {
    const today = state.data.today;
    const stay = state.data.stays.find(s => s.room_id === room.id && Number(s.status) === 1);
    if (stay) return { key: isShortStay(stay) ? 'short' : stay.check_out_date === today ? 'departing' : 'occupied', stay };
    const arrival = state.data.stays.find(s => s.room_id === room.id && Number(s.status) === 0 && s.check_in_date === today);
    return arrival ? { key: 'arriving', stay: arrival } : { key: 'vacant', stay: null };
  }

  function stayMenuItems(stay) {
    const status = Number(stay.status);
    const items = [{ action: 'stay-summary', id: stay.id, label: t('ui.summary.view'), icon: 'info' }];
    if (depositDue(stay)) items.push({ action: 'deposit-paid', id: stay.id, label: t('ui.deposit.mark_paid_amount', { amount: money(stay.deposit_amount_satang) }), icon: 'wallet' });
    if (canBook && status === 0) items.push({ action: 'edit-booking', id: stay.id, label: t('ui.booking.edit'), icon: 'edit' });
    if (canBook && status === 1 && !isShortStay(stay)) items.push({ action: 'extend', id: stay.id, label: t('ui.action.extend'), icon: 'clock' });
    if (canBook && status < 2 && isShortStay(stay)) items.push({ action: 'extend-time', id: stay.id, label: t('ui.short.extend'), icon: 'clock' });
    if (canCheckout && status === 2 && stay.feedback_rating == null) items.push({ action: 'feedback-link', id: stay.id, label: t('ui.feedback_link.action'), icon: 'qr' });
    if (canBook) items.push({ action: 'receipt', id: stay.id, label: t('ui.receipt.action'), icon: 'receipt' });
    items.push({ action: 'upload', id: stay.id, label: t('ui.action.upload'), icon: 'upload' });
    if (state.idPhotos?.has(stay.id)) items.push({ action: 'view-id-photo', id: stay.id, label: t('ui.id_photo.view'), icon: 'idCard' });
    if (canBook) {
      items.push({ separator: true });
      items.push({ action: 'delete-booking', id: stay.id, label: t('ui.booking.delete'), icon: 'trash', destructive: true });
    }
    return items;
  }

  const roomMenuItems = room => [{ action: 'delete-room', id: room.id, label: t('ui.rooms.delete'), icon: 'trash', destructive: true }];
  // A zone or type used by rooms cannot be deleted; the menu says why instead of failing afterwards.
  const categoryMenuItems = (kind, item) => [{
    action: `delete-${kind}`,
    id: item.id,
    label: item.room_count ? t('ui.category.in_use', { n: item.room_count }) : t(`ui.${kind}s.delete`),
    icon: 'trash',
    destructive: !item.room_count,
    disabled: item.room_count > 0,
  }];

  function primaryStayAction(s, size = 'sm') {
    const status = Number(s.status);
    const attributes = { 'data-id': s.id, 'data-row-primary': true };
    const tip = label => ({ ...attributes, title: label });
    if (status === 0 && canBook) return button({ label: t('ui.action.check_in'), variant: 'primary', size, iconName: 'arrive', attributes: { ...tip(t('ui.action.check_in')), 'data-action': 'check-in' } });
    if (status === 1 && canCheckout) return button({ label: t('ui.action.checkout'), variant: 'primary', size, iconName: 'depart', attributes: { ...tip(t('ui.action.checkout')), 'data-action': 'checkout' } });
    return '';
  }

  let loadingMarkup = null;

  async function load(show = true) {
    const loading = $('#loading');
    loadingMarkup ??= loading.innerHTML;
    if (show) {
      loading.innerHTML = loadingMarkup;
      loading.setAttribute('aria-busy', 'true');
      loading.hidden = false;
      if (!state.data) $('#main').dataset.state = 'loading';
    }
    try {
      const start = $('#range-start')?.value || '';
      const end = $('#range-end')?.value || '';
      const range = start && end ? `?start=${start}&end=${end}` : '';
      const yearAgo = new Date();
      yearAgo.setDate(yearAgo.getDate() - 365);
      [state.data, state.categories, state.feedback, state.feedbackYear, state.suggestions] = await Promise.all([
        api(`/api/v1/snapshot${range}`),
        api('/api/v1/room-categories'),
        api(`/api/v1/feedback${range}`),
        api(`/api/v1/feedback?start=${iso(yearAgo)}&end=${iso(new Date())}`),
        api('/api/v1/suggestions'),
      ]);
      state.idPhotos = new Map((await api('/api/v1/id-photos')).map(p => [p.stay_id, p]));
      if (isAdmin) state.users = await api('/api/v1/users');
      render();
      syncExportLink();
      delete $('#main').dataset.state;
      $('#splash')?.remove();
    } finally {
      $('#loading').hidden = true;
    }
  }

  /** No data at all: the failure card with a retry replaces the page (the toast would only repeat it). */
  function showLoadFailure(error) {
    $('#splash')?.remove();
    if (state.data) {
      toast(error.message, 'error');
      return;
    }
    $('#main').dataset.state = 'failed';
    const loading = $('#loading');
    loading.setAttribute('aria-busy', 'false');
    loading.hidden = false;
    loading.innerHTML = `<div class="card" role="alert">${emptyState({ iconName: 'error', title: t('ui.load_failed'), text: error.message, action: button({ label: t('ui.retry'), variant: 'primary', iconName: 'refresh', attributes: { 'data-action': 'retry-load' } }) })}</div>`;
  }

  function render() {
    renderAlerts();
    renderToday();
    renderRoomMap();
    renderBookings();
    renderAnalytics();
    renderRooms();
    renderCategories();
    renderGuests();
    renderUsers();
    renderFeedbackPage();
    renderSuggestions();
  }

  // ================= ADVANCE ALERTS =================
  // The bell in the top bar: bookings that check in from today to ALERT_DAYS ahead, with what to prepare for each.
  function alertItem(s) {
    const guest = state.data.guests.find(g => g.id === s.guest_id);
    const deposit = Number(s.deposit_amount_satang);
    const flags = [
      s.is_regular ? pill('accent', 'star', t('ui.guest.regular_short')) : '',
      !s.id_verified ? pill('warning', 'idCard', t('ui.flag.id_pending')) : '',
      !s.deposit_paid && deposit > 0 ? pill('warning', 'wallet', t('ui.flag.deposit_pending', { amount: money(deposit) })) : '',
      s.extra_bed ? pill('info', 'bed', t('ui.alerts.extra_bed')) : '',
      Number(s.pet_count) > 0 ? pill('accent', 'paw', t('ui.alerts.pets', { n: s.pet_count, type: s.pet_type || '' })) : '',
    ].join('');
    const notes = [
      [s.note, 'note', 'ui.alerts.stay_note'],
      [guest?.preferences, 'star', 'ui.alerts.preferences'],
      [guest?.customer_note, 'info', 'ui.alerts.guest_note'],
    ].filter(([text]) => text);
    const sub = [
      stayLength(s),
      t('ui.guests_count', { n: s.guests }),
      isShortStay(s) ? '' : t('ui.alerts.check_out', { date: thaiDate(s.check_out_date) }),
      s.booking_channel ? t(`ui.channel.${s.booking_channel}`) : '',
    ].filter(Boolean).join(' · ');
    const actions = [
      button({ label: t('ui.alerts.open_booking'), size: 'sm', iconName: 'bookings', attributes: { 'data-action': 'stay-summary', 'data-id': s.id } }),
      depositDue(s) ? depositButton(s) : '',
      s.check_in_date === state.data.today && canBook ? button({ label: t('ui.action.check_in'), variant: 'primary', size: 'sm', iconName: 'arrive', attributes: { 'data-action': 'check-in', 'data-id': s.id } }) : '',
    ].join('');
    return `<li class="alert-item">
      <span class="room-no">${h(s.room_name)}</span>
      <div class="min-w-0 flex-1">
        <p class="cell-title">${h(s.guest_name)}</p>
        <p class="cell-sub">${h(sub)}</p>
        ${flags ? `<div class="mt-1.5 flex flex-wrap gap-1.5">${flags}</div>` : ''}
        ${notes.length ? `<dl class="alert-notes">${notes.map(([text, iconName, key]) => `<div><dt>${icon(iconName)}<span>${h(t(key))}</span></dt><dd>${h(text)}</dd></div>`).join('')}</dl>` : ''}
        <div class="mt-3 flex flex-wrap gap-2">${actions}</div>
      </div>
    </li>`;
  }

  function renderPopupState() {
    const status = popupState();
    const notice = (tone, iconName, key) => `<p class="alert tone-${tone}">${icon(iconName)}<span>${h(t(key))}</span></p>`;
    $('#alerts-popups').innerHTML = {
      default: `<div class="alerts-popup-offer"><p class="text-sm text-ink-muted">${h(t('ui.alerts.popup_intro'))}</p>${button({ label: t('ui.alerts.popup_enable'), size: 'sm', iconName: 'bellRing', attributes: { 'data-action': 'enable-alert-popups' } })}</div>`,
      granted: notice('success', 'check', 'ui.alerts.popup_on'),
      denied: notice('warning', 'warning', 'ui.alerts.popup_denied'),
      unsupported: notice('neutral', 'info', 'ui.alerts.popup_unsupported'),
    }[status] ?? '';
  }

  /** Admins also hear about new "บอกเราหน่อย" messages on the bell. */
  const newMessages = () => (isAdmin ? (state.suggestions || []).filter(x => x.status === 'new') : []);

  function messageItem(x) {
    const kind = SUGGEST_KIND[x.kind] ?? SUGGEST_KIND.idea;
    return `<li class="alert-item">
      <span class="alert-message-icon tone-${kind.tone}" aria-hidden="true">${icon(kind.icon)}</span>
      <div class="min-w-0 flex-1">
        <p class="cell-title">${h(x.user_name)} <span class="font-normal text-ink-subtle">· ${h(kind.label())}</span></p>
        <p class="cell-sub"><time datetime="${h(x.created_at)}">${h(sentAt(x.created_at))}</time></p>
        <p class="alert-message-text">${h(x.message)}</p>
      </div>
    </li>`;
  }

  function renderAlerts() {
    const { today } = state.data;
    const arrivals = upcomingArrivals(state.data);
    const messages = newMessages();
    const total = arrivals.length + messages.length;
    const count = $('#alert-count');
    count.textContent = total > 99 ? '99+' : String(total);
    count.hidden = !total;
    // The visible count is part of the accessible name: "<title> 3 รายการ" (WCAG 2.5.3).
    $('#alert-count-unit').hidden = !total;
    $('[data-action="arrival-alerts"]').title = t('ui.alerts.button', { n: total });
    $('#alerts-subtitle').textContent = t(isAdmin ? 'ui.alerts.subtitle_admin' : 'ui.alerts.subtitle', { n: ALERT_DAYS });
    const days = [...new Set(arrivals.map(s => s.check_in_date))];
    const messagesSection = messages.length ? `<section class="alerts-group" aria-labelledby="alerts-messages">
        <h3 id="alerts-messages" class="alerts-group-title">${icon('message')}<span>${h(t('ui.alerts.messages_title'))}</span>${pill('warning', 'clock', t('ui.items_count', { n: messages.length }))}</h3>
        <ul class="divide-y divide-line">${messages.map(messageItem).join('')}</ul>
        ${button({ label: t('ui.alerts.open_messages'), size: 'sm', iconName: 'message', attributes: { 'data-page': 'suggest' } })}
      </section>` : '';
    const arrivalsList = arrivals.length
      ? days.map(day => {
        const items = arrivals.filter(s => s.check_in_date === day);
        return `<section class="alerts-day" aria-labelledby="alerts-day-${day}">
          <h4 id="alerts-day-${day}" class="alerts-day-title"><span>${h(dayLabel(today, day))}</span><span class="font-normal text-ink-muted">${h(longDate(day))}</span>${pill(daysUntil(today, day) === 0 ? 'info' : 'neutral', 'arrive', t('ui.items_count', { n: items.length }))}</h4>
          <ul class="divide-y divide-line">${items.map(alertItem).join('')}</ul>
        </section>`;
      }).join('')
      : (messages.length
        ? `<p class="text-sm text-ink-muted">${h(t('ui.alerts.empty', { n: ALERT_DAYS }))}</p>`
        : emptyState({ iconName: 'bell', title: t('ui.alerts.empty_title'), text: t('ui.alerts.empty', { n: ALERT_DAYS }) }));
    $('#alerts-list').innerHTML = `${messagesSection}<section class="alerts-group" aria-labelledby="alerts-arrivals">
        <h3 id="alerts-arrivals" class="alerts-group-title">${icon('arrive')}<span>${h(t('ui.alerts.arrivals_title'))}</span></h3>
        ${arrivalsList}
      </section>`;
    renderPopupState();
    notifyArrivals(arrivals, today, openAlerts);
    notifyMessages(messages.filter(x => x.user_id !== state.me), openAlerts);
  }

  function openAlerts() {
    if (!state.data) return;
    if (!$('#alerts-dialog').open) $('#alerts-dialog').showModal();
  }

  async function turnOnAlertPopups() {
    const result = await enablePopups();
    renderPopupState();
    if (result === 'granted') {
      notifyArrivals(upcomingArrivals(state.data), state.data.today, openAlerts);
      notifyMessages(newMessages().filter(x => x.user_id !== state.me), openAlerts);
    }
  }

  // ================= BOOKING SUMMARY =================
  // Everything about one booking on one screen (calendar bar, room tile, alerts, "ดูรายละเอียด" in a booking menu),
  // with the actions of its menu as buttons.
  function openStaySummary(id) {
    const s = state.data.stays.find(x => x.id === id);
    if (!s) return;
    const guest = state.data.guests.find(g => g.id === s.guest_id);
    const status = STATUS[Number(s.status)] ?? STATUS[0];
    const deposit = Number(s.deposit_amount_satang);
    const discount = Number(s.discount_amount_satang);
    const files = attachmentsOf([s.id]).length;
    const yesNo = (value, yes, no) => (value ? pill('success', 'check', t(yes)) : pill('warning', 'warning', t(no)));
    const row = (label, value) => (value === '' || value == null ? '' : `<div><dt>${h(t(label))}</dt><dd>${value}</dd></div>`);
    const group = (title, iconName, rows) => (rows ? `<section class="summary-group"><h3 class="summary-title">${icon(iconName)}<span>${h(t(title))}</span></h3><dl class="summary-list">${rows}</dl></section>` : '');
    $('#stay-summary-title').textContent = s.guest_name;
    $('#stay-summary-sub').innerHTML = `${pill(status.tone, status.icon, status.label)}<span>${h([t('ui.room_label', { name: s.room_name }), s.zone, s.room_type].filter(Boolean).join(' · '))}</span>`;
    $('#stay-summary-body').innerHTML = [
      group('ui.summary.stay', 'calendar', [
        row('ui.short.mode', isShortStay(s) ? pill('violet', 'clock', t('ui.short.short')) : ''),
        row('ui.col.check_in', h(longDate(s.check_in_date))),
        isShortStay(s) ? '' : row('ui.col.check_out', h(longDate(s.check_out_date))),
        isShortStay(s) ? row('ui.short.time', h(t('ui.short.time_value', { window: shortWindow(s), hours: shortHours(s) }))) : row('ui.col.nights', h(stayLength(s))),
        isShortStay(s) && Number(s.extension_hours) > 0 ? row('ui.short.extended', h(t('ui.short.extended_value', { n: s.extension_hours, amount: money(s.extension_fee_satang) }))) : '',
        row('ui.col.guests', h(t('ui.guests_count', { n: s.guests }))),
        isShortStay(s) ? '' : row('ui.alerts.extra_bed', h(t(s.extra_bed ? 'ui.summary.yes' : 'ui.summary.no'))),
        isShortStay(s) ? '' : row('ui.col.pet', h(Number(s.pet_count) > 0 ? t('ui.alerts.pets', { n: s.pet_count, type: s.pet_type || '' }) : t('ui.summary.no'))),
        row('ui.summary.channel', h(s.booking_channel ? t(`ui.channel.${s.booking_channel}`) : t('ui.channel.none'))),
      ].join('')),
      group('ui.summary.guest', 'user', [
        row('ui.col.phone', s.phone ? `<a class="link" href="tel:${h(String(s.phone).replace(/[^0-9+]/g, ''))}">${h(s.phone)}</a>` : h(t('ui.no_phone'))),
        row('ui.guest.type', `${h(s.customer_type || '')}${s.is_regular ? ` ${pill('accent', 'star', t('ui.guest.regular_short'))}` : ''}`),
        row('ui.alerts.preferences', guest?.preferences ? h(guest.preferences) : ''),
        row('ui.alerts.guest_note', guest?.customer_note ? h(guest.customer_note) : ''),
      ].join('')),
      group('ui.summary.payment', 'wallet', [
        row('ui.col.total', `<span class="num font-semibold">${money(s.total_amount_satang)}</span>`),
        discount > 0 ? row('ui.summary.discount', `<span class="num">${money(discount)}</span>`) : '',
        row('ui.summary.deposit', deposit > 0 ? `<span class="num">${money(deposit)}</span> ${yesNo(s.deposit_paid, 'ui.summary.paid', 'ui.summary.unpaid')}` : h(t('ui.summary.no'))),
        row('ui.col.balance', `<span class="num font-semibold">${money(balanceOf(s))}</span>`),
      ].join('')),
      group('ui.summary.checks', 'idCard', [
        row('ui.booking.id_verified', yesNo(s.id_verified, 'ui.summary.verified', 'ui.summary.not_verified')),
        row('ui.id_photo.label', h(t(state.idPhotos?.has(s.id) ? 'ui.summary.yes' : 'ui.summary.no'))),
        row('ui.summary.files', h(t('ui.summary.files_count', { n: files }))),
        s.feedback_rating != null ? row('ui.summary.rating', h(t('ui.summary.rating_value', { n: Number(s.feedback_rating).toFixed(1) }))) : '',
      ].join('')),
      s.note ? group('ui.summary.note', 'note', `<div class="sm:col-span-2"><dt class="sr-only">${h(t('ui.summary.note'))}</dt><dd class="whitespace-pre-line">${h(s.note)}</dd></div>`) : '',
    ].join('');
    const actions = stayMenuItems(s).filter(item => !item.separator && item.action !== 'stay-summary')
      .map(item => button({ label: item.label, iconName: item.icon, size: 'sm', variant: item.destructive ? 'danger' : 'secondary', attributes: { 'data-action': item.action, 'data-id': item.id } }));
    const primary = primaryStayAction(s, 'sm');
    $('#stay-summary-actions').innerHTML = `<div class="flex flex-wrap gap-2">${actions.join('')}</div>${primary ? `<div class="flex-none">${primary}</div>` : ''}`;
    if (!$('#stay-summary-dialog').open) $('#stay-summary-dialog').showModal();
    $('#stay-summary-dialog .dialog-body').scrollTop = 0;
  }

  // ================= GUEST FEEDBACK =================
  // Bookings checked out in the last data-feedback-days days without an answer, each with its QR code (links never
  // close; this is only the list of recent ones); below, the answers of the past year.
  function renderFeedbackPage() {
    const days = Number($('#app').dataset.feedbackDays || 30);
    const { today, stays } = state.data;
    const since = shiftDay(today, -days);
    const pending = stays
      .filter(s => Number(s.status) === 2 && s.feedback_rating == null && s.check_out_date >= since)
      .sort((a, b) => b.check_out_date.localeCompare(a.check_out_date));
    const step = (n, iconName, key) => `<li class="feedback-step"><span class="feedback-step-no">${n}</span>${icon(iconName)}<span>${h(t(key))}</span></li>`;
    const row = s => `<li class="flex items-center gap-3 px-4 py-3 sm:px-5">
      <span class="room-no">${h(s.room_name)}</span>
      <div class="min-w-0 flex-1">
        <p class="cell-title truncate">${h(s.guest_name)}</p>
        <p class="cell-sub">${h(t('ui.feedback_page.checked_out', { date: thaiDate(s.check_out_date) }))}</p>
      </div>
      ${canCheckout ? button({ label: t('ui.feedback_page.show_qr'), variant: 'primary', size: 'sm', iconName: 'qr', attributes: { 'data-action': 'feedback-link', 'data-id': s.id } }) : ''}
    </li>`;
    $('#feedback-page').innerHTML = `
      <section class="card" aria-labelledby="feedback-how">
        <div class="card-header flex-wrap"><h2 id="feedback-how" class="card-title">${h(t('ui.feedback_page.how_title'))}</h2>${canCheckout ? `<a class="btn btn-secondary btn-sm" href="/feedback-qr" target="_blank" rel="noopener">${icon('print')}<span>${h(t('ui.feedback_page.print_qr'))}</span></a>` : ''}</div>
        <ol class="feedback-steps card-body">
          ${step(1, 'print', 'ui.feedback_page.step1')}
          ${step(2, 'qr', 'ui.feedback_page.step2')}
          ${step(3, 'star', 'ui.feedback_page.step3')}
        </ol>
      </section>
      <section class="card mt-6" aria-labelledby="feedback-pending">
        <div class="card-header"><h2 id="feedback-pending" class="card-title">${h(t('ui.feedback_page.pending_title'))}</h2>${pill('info', 'qr', t('ui.items_count', { n: pending.length }))}</div>
        ${listOrEmpty(pending.map(row), t('ui.feedback_page.pending_empty', { n: days }))}
      </section>
      ${feedbackCard(state.feedbackYear, { id: 'feedback-year', sub: t('ui.feedback_page.answers_sub') })}`;
  }

  // ================= TELL US (บอกเราหน่อย) =================
  // Staff send ideas or problems to the administrators; everyone sees their own messages, admins see all of them and
  // mark each one read or done. The menu shows admins how many are new.
  const SUGGEST_KIND = {
    idea: { tone: 'info', icon: 'lightbulb', label: () => t('ui.suggest.kind_idea') },
    bug: { tone: 'danger', icon: 'bug', label: () => t('ui.suggest.kind_bug') },
  };
  const SUGGEST_STATUS = {
    new: { tone: 'warning', icon: 'clock', label: () => t('ui.suggest.status_new') },
    read: { tone: 'info', icon: 'eye', label: () => t('ui.suggest.status_read') },
    done: { tone: 'success', icon: 'check', label: () => t('ui.suggest.status_done') },
  };
  const sentAt = value => new Intl.DateTimeFormat('th-TH', { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(value));

  function renderSuggestions() {
    const list = state.suggestions || [];
    const fresh = list.filter(x => x.status === 'new').length;
    $$('[data-suggest-badge]').forEach(badge => {
      badge.hidden = !isAdmin || !fresh;
      badge.innerHTML = `${number(fresh)}<span class="sr-only"> ${h(t('ui.suggest.new_count'))}</span>`;
    });
    const item = x => {
      const kind = SUGGEST_KIND[x.kind] ?? SUGGEST_KIND.idea;
      const status = SUGGEST_STATUS[x.status] ?? SUGGEST_STATUS.new;
      const actions = isAdmin ? ['read', 'done'].filter(s => s !== x.status).map(s => button({
        label: t(`ui.suggest.mark_${s}`), size: 'sm', iconName: SUGGEST_STATUS[s].icon, attributes: { 'data-action': 'suggest-status', 'data-id': x.id, 'data-status': s },
      })).join('') : '';
      return `<li class="suggest-item">
        <div class="flex flex-wrap items-center gap-2">
          ${pill(kind.tone, kind.icon, kind.label())}${pill(status.tone, status.icon, status.label())}
          <span class="ml-auto text-xs text-ink-subtle"><time datetime="${h(x.created_at)}">${h(sentAt(x.created_at))}</time></span>
        </div>
        ${isAdmin ? `<p class="mt-2 text-sm font-medium text-ink">${h(x.user_name)}</p>` : ''}
        <p class="suggest-message">${h(x.message)}</p>
        ${actions ? `<div class="mt-3 flex flex-wrap gap-2">${actions}</div>` : ''}
      </li>`;
    };
    $('#suggest-list').innerHTML = `<div class="card">
      <div class="card-header"><h2 id="suggest-list-title" class="card-title">${h(t(isAdmin ? 'ui.suggest.inbox_title' : 'ui.suggest.mine_title'))}</h2>${isAdmin && fresh ? pill('warning', 'clock', t('ui.suggest.new_badge', { n: fresh })) : ''}</div>
      ${list.length ? `<ul class="divide-y divide-line">${list.map(item).join('')}</ul>` : `<div class="card-body">${emptyState({ iconName: 'message', title: t(isAdmin ? 'ui.suggest.inbox_empty' : 'ui.suggest.mine_empty') })}</div>`}
    </div>`;
  }

  // ================= TODAY =================
  function kpi(label, value, sub, iconName) {
    return `<div class="kpi"><p class="kpi-label">${icon(iconName)}<span>${h(label)}</span></p><p class="kpi-value">${value}</p><p class="kpi-sub">${h(sub)}</p></div>`;
  }

  /** What is still owed on a booking: net total less a deposit that was received (the app records no other payment). */
  const balanceDue = s => Math.max(0, Number(s.total_amount_satang) - (s.deposit_paid ? Number(s.deposit_amount_satang) : 0));

  function todayRow(s, action, { prep = false, balance = false, sub = null } = {}) {
    const guest = prep ? state.data.guests.find(g => g.id === s.guest_id) : null;
    const flags = [
      prep && s.is_regular ? pill('accent', 'star', t('ui.guest.regular_short')) : '',
      !s.id_verified && Number(s.status) === 0 ? pill('warning', 'idCard', t('ui.flag.id_pending')) : '',
      !s.deposit_paid && Number(s.deposit_amount_satang) > 0 && Number(s.status) < 2 ? pill('warning', 'wallet', t('ui.flag.deposit_pending', { amount: money(s.deposit_amount_satang) })) : '',
      prep && s.extra_bed ? pill('info', 'bed', t('ui.alerts.extra_bed')) : '',
      prep && Number(s.pet_count) > 0 ? pill('accent', 'paw', t('ui.alerts.pets', { n: s.pet_count, type: s.pet_type || '' })) : '',
      balance ? (balanceDue(s) > 0 ? pill('danger', 'wallet', t('ui.today.balance', { amount: money(balanceDue(s)) })) : pill('success', 'check', t('ui.today.balance_none'))) : '',
    ].join('');
    const notes = prep ? [
      [s.note, 'note', 'ui.alerts.stay_note'],
      [guest?.preferences, 'star', 'ui.alerts.preferences'],
    ].filter(([text]) => text) : [];
    return `<li class="flex items-center gap-3 px-4 py-3 sm:px-5">
      <span class="room-no">${h(s.room_name)}</span>
      <div class="min-w-0 flex-1">
        <p class="cell-title truncate">${h(s.guest_name)}</p>
        <p class="cell-sub">${h(sub ?? `${s.phone || t('ui.no_phone')} · ${t('ui.guests_count', { n: s.guests })} · ${stayLength(s)}`)}</p>
        ${flags ? `<div class="mt-1.5 flex flex-wrap gap-1.5">${flags}</div>` : ''}
        ${notes.length ? `<dl class="alert-notes">${notes.map(([text, iconName, key]) => `<div><dt>${icon(iconName)}<span>${h(t(key))}</span></dt><dd>${h(text)}</dd></div>`).join('')}</dl>` : ''}
      </div>
      ${action}
    </li>`;
  }

  // Rooms nobody sleeps in tonight: no booking covering tonight, and no guest still checked in past their date
  // (a room whose guest leaves today counts as free).
  function freeTonight() {
    const { today, stays, rooms } = state.data;
    const taken = new Set(stays.filter(s => (Number(s.status) === 1 && s.check_out_date !== today)
      || (Number(s.status) === 0 && s.check_in_date <= today && s.check_out_date > today)).map(s => s.room_id));
    return rooms.filter(r => !taken.has(r.id));
  }

  const listOrEmpty = (items, emptyText) => items.length
    ? `<ul class="divide-y divide-line">${items.join('')}</ul>`
    : `<p class="px-5 py-8 text-center text-sm text-ink-muted">${h(emptyText)}</p>`;

  // "พักชั่วคราววันนี้": today's short stays by time, with the time left for guests in the room and quick actions.
  function shortCard(list) {
    const now = new Date();
    const nowMinutes = (now.getHours() * 60) + now.getMinutes();
    const minutesOf = time => { const [hh, mm] = String(time || '00:00').split(':').map(Number); return (hh * 60) + mm; };
    const inRoom = list.filter(s => Number(s.status) === 1);
    const revenue = list.filter(s => Number(s.status) !== 0).reduce((sum, s) => sum + Number(s.total_amount_satang), 0);
    const rows = list.map(s => {
      const status = Number(s.status);
      const left = minutesOf(s.start_time) + (shortHours(s) * 60) - nowMinutes;
      const timing = status === 1
        ? (left < 0 ? pill('danger', 'warning', t('ui.short.over', { n: -left }))
          : left <= 15 ? pill('warning', 'clock', t('ui.short.left', { n: left }))
            : pill('violet', 'clock', t('ui.short.until', { time: shortEnd(s) })))
        : status === 0 ? pill('info', 'arrive', t('ui.short.arrives', { time: s.start_time || '' }))
          : pill('neutral', 'check', t('ui.status.checked_out_short'));
      const actions = [
        status === 0 && canBook ? button({ label: t('ui.action.check_in'), variant: 'primary', size: 'sm', iconName: 'arrive', attributes: { 'data-action': 'check-in', 'data-id': s.id } }) : '',
        status === 1 && canBook ? button({ label: t('ui.short.extend'), size: 'sm', iconName: 'clock', attributes: { 'data-action': 'extend-time', 'data-id': s.id } }) : '',
        status === 1 && canCheckout ? button({ label: t('ui.action.inspect'), variant: left < 0 ? 'primary' : 'secondary', size: 'sm', iconName: 'depart', attributes: { 'data-action': 'checkout', 'data-id': s.id } }) : '',
        status === 2 ? button({ label: t('ui.summary.view'), size: 'sm', iconName: 'info', attributes: { 'data-action': 'stay-summary', 'data-id': s.id } }) : '',
      ].filter(Boolean).join('');
      return `<li class="flex flex-wrap items-center gap-3 px-4 py-3 sm:px-5">
        <span class="room-no">${h(s.room_name)}</span>
        <div class="min-w-0 flex-1">
          <p class="cell-title truncate">${h(s.guest_name)}</p>
          <p class="cell-sub">${h(shortWindow(s))} · ${money(s.total_amount_satang)}${Number(s.extension_hours) > 0 ? ` · ${h(t('ui.short.extended_value', { n: s.extension_hours, amount: '' }).trim())}` : ''}</p>
          <div class="mt-1.5 flex flex-wrap gap-1.5">${timing}</div>
        </div>
        ${actions ? `<div class="flex w-full flex-wrap justify-end gap-2 sm:w-auto">${actions}</div>` : ''}
      </li>`;
    });
    return `<section class="card short-today mt-6" aria-labelledby="today-short">
      <div class="card-header items-start">
        <div><h3 id="today-short" class="card-title flex items-center gap-2">${icon('clock', 'h-5 w-5 text-violet')}<span>${h(t('ui.short.today_title'))}</span></h3><p class="text-sm text-ink-muted">${h(t('ui.short.today_sub', { n: inRoom.length, amount: money(revenue) }))}</p></div>
        ${canBook ? `<button type="button" class="btn btn-secondary btn-sm" data-action="new-short">${icon('plus')}<span>${h(t('ui.short.new'))}</span></button>` : ''}
      </div>
      ${rows.length ? `<ul class="divide-y divide-line">${rows.join('')}</ul>` : `<p class="px-5 pb-5 text-sm text-ink-muted">${h(t('ui.short.today_none'))}</p>`}
    </section>`;
  }

  function renderToday() {
    const { today, stays, rooms } = state.data;
    // Short stays of today have their own card (by time), so arrivals and departures list overnight stays.
    const arrivals = stays.filter(s => Number(s.status) === 0 && s.check_in_date === today && !isShortStay(s));
    const departures = stays.filter(s => Number(s.status) === 1 && s.check_out_date === today && !isShortStay(s));
    const shortToday = stays.filter(s => isShortStay(s) && s.check_in_date === today).sort((x, y) => String(x.start_time).localeCompare(String(y.start_time)));
    const inHouse = activeStays();
    const unpaid = stays.filter(s => Number(s.status) < 2 && !s.deposit_paid && Number(s.deposit_amount_satang) > 0);
    const occupancy = rooms.length ? Math.round((inHouse.length / rooms.length) * 100) : 0;
    const hour = new Date().getHours();
    const greeting = t(hour < 12 ? 'ui.today.morning' : hour < 17 ? 'ui.today.afternoon' : 'ui.today.evening');
    const notes = stays.filter(s => s.note && Number(s.status) < 2).sort((a, b) => String(b.updated_at).localeCompare(String(a.updated_at))).slice(0, 5);
    // Status left behind: still checked in after the check-out date, or still booked after the arrival date.
    const overdue = stays.filter(s => Number(s.status) === 1 && s.check_out_date < today).sort((a, b) => a.check_out_date.localeCompare(b.check_out_date));
    const missed = stays.filter(s => Number(s.status) === 0 && s.check_in_date < today).sort((a, b) => a.check_in_date.localeCompare(b.check_in_date));
    const dueTotal = departures.reduce((sum, s) => sum + balanceDue(s), 0);
    const prepCounts = [
      ['idCard', 'warning', 'ui.today.prep_id', arrivals.filter(s => !s.id_verified).length],
      ['star', 'accent', 'ui.today.prep_regular', arrivals.filter(s => s.is_regular).length],
      ['bed', 'info', 'ui.today.prep_beds', arrivals.filter(s => s.extra_bed).length],
      ['paw', 'accent', 'ui.today.prep_pets', arrivals.filter(s => Number(s.pet_count) > 0).length],
    ].filter(([, , , n]) => n);
    const tonight = freeTonight();
    const summaryButton = s => button({ label: t('ui.summary.view'), size: 'sm', iconName: 'info', attributes: { 'data-action': 'stay-summary', 'data-id': s.id } });
    const fixCard = overdue.length || missed.length ? `
      <section class="card attention-card mt-6" aria-labelledby="today-fix">
        <div class="card-header items-start"><div><h3 id="today-fix" class="card-title flex items-center gap-2 text-danger">${icon('warning', 'h-5 w-5')}<span>${h(t('ui.today.fix_title'))}</span></h3><p class="text-sm text-ink-muted">${h(t('ui.today.fix_sub'))}</p></div>${pill('danger', 'warning', t('ui.items_count', { n: overdue.length + missed.length }))}</div>
        <ul class="divide-y divide-line">
          ${overdue.map(s => todayRow(s, canCheckout ? button({ label: t('ui.action.inspect'), variant: 'primary', size: 'sm', iconName: 'depart', attributes: { 'data-action': 'checkout', 'data-id': s.id } }) : summaryButton(s), { sub: t('ui.today.overdue', { date: thaiDate(s.check_out_date) }) })).join('')}
          ${missed.map(s => todayRow(s, summaryButton(s), { sub: t('ui.today.missed', { date: thaiDate(s.check_in_date) }) })).join('')}
        </ul>
      </section>` : '';

    $('#today-desk').innerHTML = `
      <div class="section-head">
        <div>
          <p class="eyebrow">${h(longDate(today))}</p>
          <h2 class="page-heading">${h(greeting)}</h2>
        </div>
      </div>
      ${fixCard}
      <div class="kpi-strip kpi-strip-5 ${fixCard ? 'mt-6' : ''}">
        ${kpi(t('ui.today.arrivals'), number(arrivals.length), t('ui.today.arrivals_sub', { n: arrivals.filter(s => !s.id_verified).length }), 'arrive')}
        ${kpi(t('ui.today.departures'), number(departures.length), t('ui.today.departures_sub'), 'depart')}
        ${kpi(t('ui.today.in_house'), number(inHouse.length), t('ui.guests_count', { n: inHouse.reduce((sum, s) => sum + Number(s.guests), 0) }), 'bed')}
        ${kpi(t('ui.today.occupancy'), `${occupancy}%`, t('ui.today.occupancy_sub', { used: inHouse.length, total: rooms.length }), 'roomMap')}
        ${kpi(t('ui.today.deposits'), number(unpaid.length), money(unpaid.reduce((sum, s) => sum + Number(s.deposit_amount_satang), 0)), 'wallet')}
      </div>
      ${shortCard(shortToday)}
      <div class="mt-6 grid gap-6 md:grid-cols-2">
        <section class="card" aria-labelledby="today-arrivals">
          <div class="card-header"><h3 id="today-arrivals" class="card-title">${h(t('ui.today.arrivals_title'))}</h3>${pill('info', 'arrive', t('ui.items_count', { n: arrivals.length }))}</div>
          ${prepCounts.length ? `<div class="today-prep"><span class="text-xs font-medium text-ink-muted">${h(t('ui.today.prep_title'))}</span>${prepCounts.map(([iconName, tone, key, n]) => pill(tone, iconName, t(key, { n }))).join('')}</div>` : ''}
          ${listOrEmpty(arrivals.map(s => todayRow(s, canBook ? button({ label: t('ui.action.check_in'), variant: 'primary', size: 'sm', iconName: 'arrive', attributes: { 'data-action': 'check-in', 'data-id': s.id } }) : '', { prep: true })), t('ui.today.no_arrivals'))}
        </section>
        <section class="card" aria-labelledby="today-departures">
          <div class="card-header"><h3 id="today-departures" class="card-title">${h(t('ui.today.departures_title'))}</h3>${pill('warning', 'depart', t('ui.items_count', { n: departures.length }))}</div>
          ${departures.length ? `<div class="today-prep"><span class="text-xs font-medium text-ink-muted">${h(t('ui.today.balance_total_label'))}</span><span class="text-sm font-semibold tabular-nums ${dueTotal ? 'text-danger' : 'text-ink'}">${money(dueTotal)}</span></div>` : ''}
          ${listOrEmpty(departures.map(s => todayRow(s, canCheckout ? button({ label: t('ui.action.inspect'), variant: 'primary', size: 'sm', iconName: 'depart', attributes: { 'data-action': 'checkout', 'data-id': s.id } }) : '', { balance: true })), t('ui.today.no_departures'))}
        </section>
      </div>
      <section class="card mt-6" aria-labelledby="today-tonight">
        <div class="card-header items-start"><div><h3 id="today-tonight" class="card-title">${h(t('ui.today.tonight_title'))}</h3><p class="text-sm text-ink-muted">${h(t('ui.today.tonight_sub'))}</p></div>${pill(tonight.length ? 'success' : 'neutral', 'vacant', t('ui.today.tonight_count', { n: tonight.length }))}</div>
        <div class="card-body">${tonight.length ? `<ul class="tonight-grid">${tonight.map(r => `<li class="tonight-room">
            <span class="room-no">${h(r.name)}</span>
            <div class="min-w-0 flex-1">
              <p class="cell-title truncate">${h(r.type)} · ${h(r.zone)}</p>
              <p class="cell-sub">${h(t('ui.today.per_night', { price: money(r.price_satang) }))} · ${h(t('ui.today.max_guests', { n: r.max_guests }))}${r.is_pet_friendly ? ` · ${h(t('ui.today.pet_ok'))}` : ''}</p>
            </div>
            ${canBook ? `<button type="button" class="btn btn-secondary btn-sm" data-action="new-booking" data-id="${h(r.id)}">${icon('plus')}<span>${h(t('ui.today.book'))}</span><span class="sr-only"> ${h(t('ui.room_label', { name: r.name }))}</span></button>` : ''}
          </li>`).join('')}</ul>` : `<p class="py-4 text-center text-sm text-ink-muted">${h(t('ui.today.tonight_none'))}</p>`}</div>
      </section>
      <section class="card mt-6" aria-labelledby="today-rooms">
        <div class="card-header"><h3 id="today-rooms" class="card-title">${h(t('ui.today.rooms_title'))}</h3><button type="button" class="link text-sm" data-page="room-map">${h(t('ui.today.open_room_map'))}</button></div>
        <div class="card-body">
          <ul class="flex flex-wrap gap-2">${rooms.map(room => {
            const status = ROOM_STATES[roomStatus(room).key];
            return `<li class="room-dot tone-${status.tone}" title="${h(t('ui.room_label', { name: room.name }))} · ${h(status.label)}">${icon(status.icon)}<span>${h(room.name)}</span><span class="sr-only">${h(status.label)}</span></li>`;
          }).join('')}</ul>
          <p class="mt-3 flex flex-wrap gap-x-4 gap-y-1 text-xs text-ink-muted">${Object.values(ROOM_STATES).map(x => `<span class="inline-flex items-center gap-1.5"><span class="legend-swatch tone-${x.tone}"></span>${h(x.label)}</span>`).join('')}</p>
        </div>
      </section>
      <div class="mt-6 grid gap-6 md:grid-cols-2">
        <section class="card" aria-labelledby="today-deposits">
          <div class="card-header"><h3 id="today-deposits" class="card-title">${h(t('ui.today.deposits_title'))}</h3><button type="button" class="link text-sm" data-page="bookings">${h(t('ui.today.open_bookings'))}</button></div>
          ${listOrEmpty(unpaid.slice(0, 6).map(s => todayRow(s, depositDue(s) ? depositButton(s) : '')), t('ui.today.no_deposits'))}
        </section>
        <section class="card" aria-labelledby="today-notes">
          <div class="card-header"><h3 id="today-notes" class="card-title">${h(t('ui.today.notes_title'))}</h3></div>
          <div class="card-body">${notes.length ? `<ol class="timeline">${notes.map(s => `
            <li class="timeline-item tone-${STATUS[Number(s.status)].tone}">
              <p class="text-sm font-medium text-ink">${h(t('ui.room_label', { name: s.room_name }))} · ${h(s.guest_name)}</p>
              <p class="mt-0.5 text-sm text-ink-muted">${h(s.note)}</p>
              <p class="mt-0.5 text-xs text-ink-subtle">${h(shortDate(s.check_in_date))} – ${h(shortDate(s.check_out_date))}</p>
            </li>`).join('')}</ol>` : `<p class="py-4 text-center text-sm text-ink-muted">${h(t('ui.today.no_notes'))}</p>`}</div>
        </section>
      </div>`;
  }

  // ================= ROOM BOARD =================
  function renderRoomMap() {
    const rooms = state.data.rooms.map(room => ({ room, ...roomStatus(room) }));
    const zones = byZoneOrder(new Set(rooms.map(x => x.room.zone)));
    const chip = (attr, value, label, count, current, tone = '') => `<button type="button" class="chip" data-${attr}="${h(value)}" aria-pressed="${current === value}">${tone ? `<span class="legend-swatch tone-${tone}"></span>` : ''}<span>${h(label)}</span><span class="count">${count}</span></button>`;

    // Free = nobody in the room right now (vacant or arriving today); busy = a guest is in (occupied or leaving today).
    const isFree = x => x.key === 'vacant' || x.key === 'arriving';
    const free = rooms.filter(isFree).length;
    const busyPercent = rooms.length ? Math.round(((rooms.length - free) / rooms.length) * 100) : 0;
    const hero = `<div class="room-hero">
        <div class="room-hero-head">
          <span class="room-hero-mark">${icon('home')}</span>
          <div class="min-w-0"><p class="room-hero-title">${h(t('app_name'))}</p><p class="room-hero-date">${h(longDate(state.data.today))}</p></div>
        </div>
        <dl class="room-hero-stats">
          <div class="room-hero-stat"><dt>${icon('vacant')}<span>${h(t('ui.room_state.vacant'))}</span></dt><dd>${number(free)}</dd></div>
          <div class="room-hero-stat"><dt>${icon('bed')}<span>${h(t('ui.room_board.in_use'))}</span></dt><dd>${number(rooms.length - free)}</dd></div>
          <div class="room-hero-stat"><dt>${icon('rooms')}<span>${h(t('ui.room_board.all_rooms'))}</span></dt><dd>${number(rooms.length)}</dd></div>
        </dl>
        <div class="room-hero-bar" role="img" aria-label="${h(t('ui.room_board.occupancy', { n: busyPercent }))}"><span style="width:${busyPercent}%"></span></div>
        <p class="room-hero-note">${h(t('ui.room_board.occupancy', { n: busyPercent }))}</p>
      </div>`;
    $('#room-summary').innerHTML = rooms.length ? `
      ${hero}
      <div class="chip-row mb-2" role="group" aria-label="${h(t('ui.room_board.state_filter'))}">
        ${chip('room-state', '', t('ui.filter.all'), rooms.length, state.roomState)}
        ${Object.entries(ROOM_STATES).map(([key, x]) => chip('room-state', key, x.label, rooms.filter(r => r.key === key).length, state.roomState, x.tone)).join('')}
      </div>
      ${zones.length > 1 ? `<div class="chip-row mb-5" role="group" aria-label="${h(t('ui.room_board.zone_filter'))}">
        ${chip('room-zone', '', t('ui.room_board.all_zones'), rooms.length, state.roomZone)}
        ${zones.map(zone => chip('room-zone', zone, zone, rooms.filter(r => r.room.zone === zone).length, state.roomZone)).join('')}
      </div>` : '<div class="mb-5"></div>'}` : '';

    if (!rooms.length) {
      $('#room-map').innerHTML = `<div class="card">${emptyState({
        iconName: 'rooms',
        title: t('ui.rooms.empty_title'),
        text: t('ui.rooms.empty_text'),
        action: canManageRooms ? button({ label: t('ui.rooms.new'), variant: 'primary', iconName: 'plus', attributes: { 'data-action': 'new-room' } }) : '',
      })}</div>`;
      return;
    }

    const shown = rooms.filter(x => (!state.roomState || x.key === state.roomState) && (!state.roomZone || x.room.zone === state.roomZone));
    if (!shown.length) {
      $('#room-map').innerHTML = `<div class="card">${emptyState({ iconName: 'roomMap', title: t('ui.room_board.no_match'), action: button({ label: t('ui.filter.clear'), attributes: { 'data-action': 'clear-room-filters' } }) })}</div>`;
      return;
    }

    $('#room-map').innerHTML = byZoneOrder(new Set(shown.map(x => x.room.zone))).map(zone => {
      const inZone = shown.filter(x => x.room.zone === zone);
      return `<section class="mb-8" aria-label="${h(zone)}">
        <h2 class="room-zone-head"><span class="room-zone-name">${icon('roomMap')}<span>${h(zone)}</span></span>${pill('success', 'vacant', t('ui.room_board.free_of', { free: inZone.filter(isFree).length, total: inZone.length }))}</h2>
        <div class="room-grid">${inZone.map(({ room, key, stay }) => {
          const status = ROOM_STATES[key];
          // A guest's name without the honorific, so it fits a small tile; the full details are in the title.
          const guest = stay ? String(stay.guest_name).replace(/^(คุณ|Mr\.?|Mrs\.?|Ms\.?)\s*/i, '') : '';
          const detail = stay
            ? (key === 'arriving' ? t('ui.room_board.arrives_today') : key === 'short' ? shortWindow(stay) : t('ui.room_board.leaves', { date: shortDate(stay.check_out_date) }))
            : `${money(room.price_satang)} ${t('ui.per_night')}`;
          const title = [t('ui.room_label', { name: room.name }), room.type, status.label, stay?.guest_name, detail].filter(Boolean).join(' · ');
          return `<button type="button" class="room-tile tone-${status.tone}" data-action="${stay ? 'stay-summary' : 'new-booking'}" data-id="${stay?.id || room.id}" title="${h(title)}">
            <span class="room-tile-icon" aria-hidden="true">${icon(status.icon)}</span>
            <span class="room-tile-no">${h(room.name)}</span>
            <span class="room-tile-state">${h(status.label)}</span>
            <span class="room-tile-meta">${stay ? h(guest) : money(room.price_satang)}</span>
            ${room.is_pet_friendly ? `<span class="room-tile-pet">${icon('paw')}<span class="sr-only">${h(t('ui.pet_friendly'))}</span></span>` : ''}
          </button>`;
        }).join('')}</div>
      </section>`;
    }).join('');
  }

  // ================= BOOKINGS =================
  const query = id => ($(`#${id}`)?.value || '').trim();

  function filteredStays() {
    const q = query('stay-search').toLocaleLowerCase('th');
    const status = $('#stay-status')?.value ?? '';
    return state.data.stays.filter(s =>
      (status === '' || String(s.status) === status)
      && (!q || [s.guest_name, s.phone, s.room_name, s.zone, s.note].some(v => String(v || '').toLocaleLowerCase('th').includes(q))));
  }

  function stayColumns(q) {
    return [
      {
        key: 'guest', label: t('ui.col.guest'), className: 'cell-lead', value: s => s.guest_name,
        cell: s => {
          const files = attachmentsOf([s.id]);
          return `<p class="cell-title flex items-center gap-1.5"><span>${highlight(s.guest_name, q)}</span>${state.idPhotos?.has(s.id) ? `<span class="text-ink-subtle" title="${h(t('ui.id_photo.on_file'))}">${icon('idCard', 'h-3.5 w-3.5')}<span class="sr-only">${h(t('ui.id_photo.on_file'))}</span></span>` : ''}</p><p class="cell-sub">${highlight(s.phone || t('ui.no_phone'), q)}</p>
            ${s.note ? `<p class="cell-sub cell-note mt-0.5 flex items-start gap-1" title="${h(s.note)}">${icon('note', 'mt-0.5 h-3.5 w-3.5')}<span class="truncate">${highlight(s.note, q)}</span></p>` : ''}
            ${files.length ? `<p class="mt-0.5 flex flex-wrap gap-x-3">${files.map(f => `<a class="link inline-flex min-h-6 items-center gap-1 text-xs" href="/files/${f.id}" target="_blank" rel="noopener">${icon('attachment', 'h-3.5 w-3.5')}${h(f.original_name)}</a>`).join('')}</p>` : ''}`;
        },
      },
      { key: 'room', label: t('ui.col.room'), className: 'whitespace-nowrap', value: s => s.room_name, cell: s => `<span class="inline-flex items-center gap-2"><span class="room-no">${highlight(s.room_name, q)}</span><span class="cell-sub tablet-hide">${highlight(s.zone, q)}</span></span>` },
      { key: 'check_in', label: t('ui.col.check_in'), className: 'whitespace-nowrap', firstDir: 'desc', value: s => s.check_in_date, cell: s => `<time datetime="${s.check_in_date}">${h(thaiDate(s.check_in_date))}</time>${isShortStay(s) ? `<span class="cell-sub block">${h(shortWindow(s))}</span>` : `<span class="cell-sub tablet-only">→ <time datetime="${s.check_out_date}">${h(thaiDate(s.check_out_date))}</time></span>`}` },
      { key: 'check_out', label: t('ui.col.check_out'), className: 'whitespace-nowrap', tabletHide: true, firstDir: 'desc', value: s => s.check_out_date, cell: s => `<time datetime="${s.check_out_date}">${h(thaiDate(s.check_out_date))}</time>${isShortStay(s) ? `<span class="cell-sub block">${h(shortEnd(s))}</span>` : ''}` },
      { key: 'nights', label: t('ui.col.nights'), num: true, optional: true, mobileHide: true, tabletHide: true, value: s => stayNights(s), cell: s => (isShortStay(s) ? `<span class="text-ink-subtle">${h(t('ui.short.badge'))}</span>` : number(stayNights(s))) },
      { key: 'guests', label: t('ui.col.guests'), num: true, optional: true, mobileHide: true, tabletHide: true, value: s => Number(s.guests), cell: s => number(s.guests) },
      {
        key: 'status', label: t('ui.col.status'), value: s => Number(s.status),
        cell: s => `<span class="inline-flex flex-wrap justify-end gap-1 sm:justify-start">${statusPill(s.status)}${!s.deposit_paid && Number(s.deposit_amount_satang) > 0 && Number(s.status) < 2 ? pill('warning', 'wallet', t('ui.flag.deposit_short')) : ''}</span>`,
      },
      { key: 'channel', label: t('ui.col.channel'), optional: true, mobileHide: true, tabletHide: true, value: s => channelLabel(s.booking_channel), cell: s => `<span class="${s.booking_channel ? 'text-ink' : 'text-ink-subtle'}">${h(channelLabel(s.booking_channel))}</span>` },
      { key: 'total', label: t('ui.col.total'), num: true, firstDir: 'desc', value: s => Number(s.total_amount_satang), cell: s => money(s.total_amount_satang) },
      { key: 'balance', label: t('ui.col.balance'), num: true, optional: true, mobileHide: true, tabletHide: true, firstDir: 'desc', value: balanceOf, cell: s => `<span class="${balanceOf(s) ? 'text-ink' : 'text-ink-subtle'}">${money(balanceOf(s))}</span>` },
      { key: 'actions', label: t('ui.col.actions'), hideLabel: true, className: 'actions', cell: s => `<span class="inline-flex items-center gap-1">${primaryStayAction(s)}${menuTriggerButton({ context: 'stay', id: s.id, label: t('ui.booking.menu', { room: s.room_name }), size: 'sm' })}</span>` },
    ];
  }

  function renderStatusChips() {
    const current = $('#stay-status').value;
    const counts = [0, 1, 2].map(x => state.data.stays.filter(s => Number(s.status) === x).length);
    $('#stay-status-chips').innerHTML = [
      `<button type="button" class="chip" data-stay-status="" aria-pressed="${current === ''}"><span>${h(t('ui.filter.all'))}</span><span class="count">${state.data.stays.length}</span></button>`,
      ...STATUS.map((x, i) => `<button type="button" class="chip" data-stay-status="${i}" aria-pressed="${current === String(i)}"><span class="legend-swatch tone-${x.tone}"></span><span>${h(x.label)}</span><span class="count">${counts[i]}</span></button>`),
    ].join('');
  }

  function renderBookings() {
    if (!state.data) return;
    renderStatusChips();
    const q = query('stay-search');
    $('#booking-list').innerHTML = renderTable({
      state: state.tables.bookings,
      columns: stayColumns(q),
      rows: filteredStays(),
      caption: t('ui.nav.bookings'),
      empty: `<div class="card">${emptyState({
        iconName: 'bookings',
        title: t('ui.bookings.empty_title'),
        text: t('ui.bookings.empty_text'),
        action: [
          q || $('#stay-status').value ? clearSearchButton('bookings') : '',
          canBook ? button({ label: t('ui.booking.new'), variant: 'primary', iconName: 'plus', attributes: { 'data-action': 'new-booking' } }) : '',
        ].join(''),
      })}</div>`,
    });
    renderCalendar();
  }

  // Opens the bookings page filtered to one booking, with the calendar on its month and arrival day (listed below it).
  function showStay(id) {
    const stay = state.data.stays.find(s => s.id === id);
    $('#stay-search').value = stay?.guest_name || '';
    if (stay) {
      const [year, month] = stay.check_in_date.split('-').map(Number);
      state.calendar = new Date(year, month - 1, 1);
      state.selectedDay = stay.check_in_date;
      state.calendarShown = null;
    }
    renderBookings();
    navigate('bookings');
  }

  const clearSearchButton = list => button({ label: t('ui.search.clear'), iconName: 'close', attributes: { 'data-action': 'clear-search', 'data-list': list } });

  // Room chart: one row per room, one column per night of the month, one bar per booking (guest name + status icon).
  // Bars follow the list's search and status filters; a bar opens the booking menu, a day header lists that day below.
  function renderCalendar() {
    const month = state.calendar.getMonth();
    const year = state.calendar.getFullYear();
    const first = new Date(year, month, 1);
    const days = new Date(year, month + 1, 0).getDate();
    const start = iso(first);
    const end = iso(new Date(year, month, days + 1));
    const dayIndex = date => Math.round((new Date(`${date}T00:00:00`) - first) / 86400000);
    const weekday = new Intl.DateTimeFormat('th-TH', { weekday: 'narrow' });
    state.selectedDay ??= state.data.today;

    const dates = Array.from({ length: days }, (_, i) => new Date(year, month, i + 1));
    const header = dates.map((d, i) => {
      const date = iso(d);
      const weekend = d.getDay() === 0 || d.getDay() === 6;
      return `<button type="button" class="tl-day ${weekend ? 'is-weekend' : ''} ${date === state.data.today ? 'is-today' : ''}" style="grid-column:${i + 2}" data-calendar-day="${date}" aria-pressed="${state.selectedDay === date}">
        <span class="tl-weekday" aria-hidden="true">${h(weekday.format(d))}</span><span class="tl-date" aria-hidden="true">${i + 1}</span><span class="sr-only">${h(thaiDate(date))}</span>
      </button>`;
    }).join('');

    // A short stay begins and ends on one day; it is drawn across that day.
    const lastDay = s => (isShortStay(s) ? shiftDay(s.check_out_date, 1) : s.check_out_date);
    const stays = filteredStays().filter(s => s.check_in_date < end && lastDay(s) > start);
    const rows = state.data.rooms.map((room, r) => {
      const row = r + 2;
      const cells = dates.map((d, i) => `<div class="tl-cell ${d.getDay() === 0 || d.getDay() === 6 ? 'is-weekend' : ''} ${iso(d) === state.data.today ? 'is-today' : ''}" style="grid-row:${row};grid-column:${i + 2}" aria-hidden="true"></div>`).join('');
      // Checked-out bars first, so a current booking is drawn on top if an old one overlaps it.
      const bars = stays.filter(s => s.room_id === room.id).sort((a, b) => Number(b.status === 2) - Number(a.status === 2) || a.check_in_date.localeCompare(b.check_in_date)).map(s => {
        const from = Math.max(0, dayIndex(s.check_in_date));
        const to = Math.min(days, dayIndex(lastDay(s)));
        const status = STATUS[Number(s.status)] ?? STATUS[0];
        const short = isShortStay(s);
        const label = [s.guest_name, `${t('ui.col.room')} ${s.room_name}`, short ? thaiDate(s.check_in_date) : `${thaiDate(s.check_in_date)} – ${thaiDate(s.check_out_date)}`, stayLength(s), t('ui.guests_count', { n: s.guests }), status.label].join(' · ');
        const classes = ['tl-bar', `tone-${short ? 'violet' : status.tone}`, dayIndex(s.check_in_date) < 0 ? 'is-cont-start' : '', dayIndex(lastDay(s)) > days ? 'is-cont-end' : ''].filter(Boolean).join(' ');
        return `<button type="button" class="${classes}" style="grid-row:${row};grid-column:${from + 2} / ${to + 2}" data-action="stay-summary" data-id="${s.id}" title="${h(label)}">
          ${icon(short ? 'clock' : status.icon, 'h-3.5 w-3.5 flex-none')}<span class="truncate">${h(barName(s.guest_name))}</span>${to - from > 2 ? `<span class="tl-bar-meta">${h(stayLength(s))}</span>` : ''}<span class="sr-only"> · ${h(label)}</span>
        </button>`;
      }).join('');
      return `<div class="tl-room" style="grid-row:${row}"><span class="room-no">${h(room.name)}</span><span class="tl-room-meta">${h(room.type)}</span></div>${cells}${bars}`;
    }).join('');

    const selected = state.data.stays.filter(s => s.check_in_date <= state.selectedDay && s.check_out_date >= state.selectedDay);
    const key = `${year}-${month}`;
    const keep = state.calendarShown === key ? $('#booking-calendar .tl-scroll')?.scrollLeft : undefined;
    $('#booking-calendar').innerHTML = `
      <div class="card">
        <div class="card-header flex-wrap gap-3">
          <div class="flex items-center gap-1">
            ${button({ label: t('ui.calendar.previous'), iconName: 'chevronLeft', iconOnly: true, variant: 'ghost', size: 'sm', attributes: { 'data-calendar-nav': '-1' } })}
            <h2 class="min-w-[9rem] text-center text-base font-semibold" aria-live="polite">${h(monthTitle(first))}</h2>
            ${button({ label: t('ui.calendar.next'), iconName: 'chevronRight', iconOnly: true, variant: 'ghost', size: 'sm', attributes: { 'data-calendar-nav': '1' } })}
          </div>
          <div class="flex flex-wrap items-center gap-2">
            <span class="tl-legend">${STATUS.map(x => pill(x.tone, x.icon, x.label)).join('')}</span>
            ${button({ label: t('ui.calendar.today'), size: 'sm', iconName: 'calendar', attributes: { 'data-calendar-today': true } })}
          </div>
        </div>
        <p class="px-4 pt-3 text-sm text-ink-muted sm:px-5">${h(t('ui.calendar.hint'))}</p>
        <div class="tl-scroll" tabindex="0" role="region" aria-label="${h(t('ui.calendar.scroll'))}">
          <div class="tl-grid" style="--tl-days:${days}">
            <div class="tl-corner">${h(t('ui.col.room'))}</div>
            ${header}
            ${rows}
          </div>
        </div>
      </div>
      <section class="mt-6" aria-labelledby="calendar-day-title">
        <h3 id="calendar-day-title" class="mb-3 flex items-center gap-2 text-base font-semibold">${icon('calendar', 'text-ink-subtle')}<span>${h(t('ui.calendar.day_title', { date: thaiDate(state.selectedDay) }))}</span></h3>
        ${renderTable({ state: state.tables.day, columns: stayColumns(''), rows: selected, caption: thaiDate(state.selectedDay), paginate: false, empty: `<div class="card">${emptyState({ iconName: 'calendar', title: t('ui.calendar.empty') })}</div>` })}
      </section>`;
    if (keep !== undefined) $('#booking-calendar .tl-scroll').scrollLeft = keep;
    else scrollCalendar();
    state.calendarShown = key;
  }

  // Bars are narrow, so they drop the honorific; the full name stays in the label and tooltip.
  const barName = name => name.replace(/^คุณ\s*/, '') || name;

  // Brings the selected day (or today) into view, a day after the sticky room column.
  function scrollCalendar() {
    const scroller = $('#booking-calendar .tl-scroll');
    const day = scroller?.querySelector(`[data-calendar-day="${state.selectedDay}"]`) ?? scroller?.querySelector('.tl-day.is-today');
    if (!scroller || !day || !scroller.offsetWidth) return;
    const room = scroller.querySelector('.tl-corner').offsetWidth;
    scroller.scrollLeft = Math.max(0, day.offsetLeft - room - day.offsetWidth);
  }

  const CHANNEL_TONES = { walk_in: 'accent', phone: 'violet', line: 'success', page_chat: 'primary' };
  const channelTone = code => CHANNEL_TONES[code] ?? (code ? 'info' : 'neutral');
  const channelLabel = code => (code && [...$('#booking-channel').options].find(o => o.value === code)?.text) || t('ui.channel.none');

  // ================= REPORTS =================
  function breakdown(title, parts) {
    const total = Math.max(1, parts.reduce((sum, p) => sum + p.value, 0));
    return `<section class="card" aria-label="${h(title)}">
      <div class="card-header"><h2 class="card-title">${h(title)}</h2></div>
      <div class="card-body">
        <div class="stack-bar" aria-hidden="true">${parts.filter(p => p.value).map(p => `<span class="tone-${p.tone}" style="width:${(p.value / total) * 100}%"></span>`).join('')}</div>
        <ul class="mt-4 space-y-2 text-sm">${parts.map(p => `<li class="flex items-center justify-between gap-3"><span class="inline-flex items-center gap-2 text-ink-muted"><span class="legend-swatch tone-${p.tone}"></span>${h(p.label)}</span><span class="tabular-nums text-ink">${number(p.value)} <span class="text-ink-subtle">· ${Math.round((p.value / total) * 100)}%</span></span></li>`).join('')}</ul>
      </div>
    </section>`;
  }

  const figureGroup = (title, items) => `<section aria-label="${h(title)}"><h2 class="mb-2 text-sm font-medium text-ink-muted">${h(title)}</h2><dl class="figure-list">${items.map(([label, value]) => `<div class="figure"><dt>${h(label)}</dt><dd>${value}</dd></div>`).join('')}</dl></section>`;

  function chartCard(id, title, subtitle, total, points, table, legend = []) {
    return `<section class="card" aria-labelledby="${id}-title">
      <div class="card-header items-start">
        <div><h2 id="${id}-title" class="card-title">${h(title)}</h2><p class="text-sm text-ink-muted">${h(subtitle)}</p></div>
        <p class="text-base font-semibold tabular-nums text-ink">${total}</p>
      </div>
      <div class="card-body">
        ${barChart(points)}
        ${legend.length ? chartLegend(legend) : ''}
        <button type="button" class="link no-print mt-3 text-sm" data-toggle-table="${id}-table" aria-expanded="false" aria-controls="${id}-table">${h(t('ui.reports.show_table'))}</button>
        ${chartTable({ id: `${id}-table`, ...table })}
      </div>
    </section>`;
  }

  // Bookings that start in the report range, grouped by channel; revenue counts checked-in and checked-out stays only,
  // like the net revenue figure above.
  function channelCard(a) {
    const started = state.data.stays.filter(s => s.check_in_date >= a.start && s.check_in_date <= a.end);
    const codes = [...[...$('#booking-channel').options].map(o => o.value).filter(Boolean), ''];
    const rows = codes.map(code => {
      const stays = started.filter(s => (codes.includes(s.booking_channel) ? s.booking_channel : '') === code);
      const billable = stays.filter(s => Number(s.status) !== 0);
      return {
        code,
        label: channelLabel(code),
        count: stays.length,
        guests: stays.reduce((sum, s) => sum + Number(s.guests), 0),
        nights: stays.reduce((sum, s) => sum + stayNights(s), 0),
        revenue: billable.reduce((sum, s) => sum + Number(s.total_amount_satang), 0),
      };
    }).filter(r => r.count).sort((x, y) => (x.code === '') - (y.code === '') || y.count - x.count);
    const total = started.length;
    const share = r => (total ? Math.round((r.count / total) * 100) : 0);
    const top = rows.find(r => r.code && r.count);
    return `<section class="card mt-6" aria-labelledby="channels-title">
      <div class="card-header items-start">
        <div><h2 id="channels-title" class="card-title">${h(t('ui.reports.channels_title'))}</h2><p class="text-sm text-ink-muted">${h(t('ui.reports.channels_sub'))}</p></div>
        ${top ? `<p class="text-sm text-ink-muted">${h(t('ui.reports.channels_top'))} <span class="font-semibold text-ink">${h(top.label)}</span> <span class="tabular-nums">${share(top)}%</span></p>` : ''}
      </div>
      ${total ? `<div class="card-body pt-0"><div class="stack-bar" aria-hidden="true">${rows.map(r => `<span class="tone-${channelTone(r.code)}" style="width:${(r.count / total) * 100}%"></span>`).join('')}</div></div>` : ''}
      <div class="table-wrap">
        <table class="data-table">
          <caption class="sr-only">${h(t('ui.reports.channels_title'))}</caption>
          <thead><tr>
            <th scope="col">${h(t('ui.col.channel'))}</th>
            <th scope="col" class="num">${h(t('ui.reports.bookings'))}</th>
            <th scope="col" class="hidden w-1/4 sm:table-cell">${h(t('ui.reports.channels_share'))}</th>
            <th scope="col" class="num hidden xl:table-cell">${h(t('ui.reports.guests'))}</th>
            <th scope="col" class="num hidden xl:table-cell">${h(t('ui.reports.room_nights'))}</th>
            <th scope="col" class="num">${h(t('ui.reports.net_revenue'))}</th>
          </tr></thead>
          <tbody>${rows.map(r => `<tr>
            <td class="font-medium ${r.code ? 'text-ink' : 'text-ink-subtle'}"><span class="inline-flex items-center gap-2"><span class="legend-swatch tone-${channelTone(r.code)}" aria-hidden="true"></span>${h(r.label)}</span></td>
            <td class="num">${number(r.count)} <span class="text-ink-subtle">· ${share(r)}%</span></td>
            <td class="hidden sm:table-cell"><div class="stack-bar" aria-hidden="true">${r.count ? `<span class="tone-${channelTone(r.code)}" style="width:${share(r)}%"></span>` : ''}</div></td>
            <td class="num hidden xl:table-cell">${number(r.guests)}</td>
            <td class="num hidden xl:table-cell">${number(r.nights)}</td>
            <td class="num">${money(r.revenue)}</td>
          </tr>`).join('') || `<tr><td colspan="6" class="py-6 text-center text-ink-subtle">${h(t('ui.reports.channels_empty'))}</td></tr>`}</tbody>
        </table>
      </div>
    </section>`;
  }

  // Short stays that start in the report range; revenue counts checked-in and checked-out ones, like the totals.
  function shortFigures(a) {
    const list = state.data.stays.filter(s => isShortStay(s) && s.check_in_date >= a.start && s.check_in_date <= a.end);
    const billable = list.filter(s => Number(s.status) !== 0);
    return [
      [t('ui.reports.short_count'), number(list.length)],
      [t('ui.reports.short_revenue'), money(billable.reduce((sum, s) => sum + Number(s.total_amount_satang), 0))],
      [t('ui.reports.short_extensions'), money(billable.reduce((sum, s) => sum + Number(s.extension_fee_satang || 0), 0))],
    ];
  }

  function renderAnalytics() {
    const a = state.data.analytics;
    const percent = value => `${(value * 100).toFixed(1)}%`;
    const weekend = date => [0, 6].includes(new Date(`${date}T00:00:00`).getDay());
    const fullness = d => {
      const share = a.total_rooms ? d.occupied / a.total_rooms : 0;
      return share >= 0.6 ? 'violet' : share >= 0.3 ? 'primary' : 'info';
    };
    $('#report-print-range').textContent = `${thaiDate(a.start)} – ${thaiDate(a.end)}`;
    $('#analytics').innerHTML = `
      <div class="grid gap-6 sm:grid-cols-2 lg:grid-cols-3">
        ${figureGroup(t('ui.reports.group.stays'), [
          [t('ui.reports.bookings'), number(a.booking_count)],
          [t('ui.reports.checked_in'), number(a.check_in_count)],
          [t('ui.reports.checked_out'), number(a.check_out_count)],
          [t('ui.reports.guests'), h(t('ui.guests_count', { n: number(a.guest_count) }))],
          [t('ui.reports.room_nights'), h(t('ui.nights_count', { n: number(a.occupied_room_nights) }))],
          [t('ui.reports.occupancy'), percent(a.occupancy_rate)],
        ])}
        ${figureGroup(t('ui.reports.group.money'), [
          [t('ui.reports.net_revenue'), money(a.net_revenue_satang)],
          [t('ui.reports.discounts'), money(a.discount_satang)],
          [t('ui.reports.deposits_received'), money(a.deposit_received_satang)],
          [t('ui.reports.deposits_pending'), money(a.deposit_pending_satang)],
        ])}
        ${figureGroup(t('ui.reports.group.other'), [
          [t('ui.reports.pet_bookings'), number(a.pet_bookings)],
          ...shortFigures(a),
        ])}
      </div>
      <div class="mt-6 grid gap-6 lg:grid-cols-2">
        ${chartCard('revenue', t('ui.reports.revenue_title'), t('ui.reports.revenue_sub'), money(a.net_revenue_satang), {
          label: t('ui.reports.revenue_title'),
          format: value => money(Math.round(value)),
          points: a.daily.map(d => ({ label: d.date.slice(8), value: Number(d.revenue_satang), tone: weekend(d.date) ? 'accent' : 'success', title: `${thaiDate(d.date)}: ${money(d.revenue_satang)}` })),
        }, { caption: t('ui.reports.revenue_title'), headers: [t('ui.col.date'), t('ui.reports.net_revenue')], rows: a.daily.map(d => [thaiDate(d.date), money(d.revenue_satang)]) },
        [{ tone: 'success', label: t('ui.reports.legend.weekday') }, { tone: 'accent', label: t('ui.reports.legend.weekend') }])}
        ${chartCard('occupancy', t('ui.reports.occupancy_title'), t('ui.reports.occupancy_sub', { n: a.total_rooms }), percent(a.occupancy_rate), {
          label: t('ui.reports.occupancy_title'),
          format: value => number(Math.round(value)),
          points: a.daily.map(d => ({ label: d.date.slice(8), value: d.occupied, tone: fullness(d), title: `${thaiDate(d.date)}: ${d.occupied}/${a.total_rooms}` })),
        }, { caption: t('ui.reports.occupancy_title'), headers: [t('ui.col.date'), t('ui.reports.rooms_used')], rows: a.daily.map(d => [thaiDate(d.date), `${d.occupied}/${a.total_rooms}`]) },
        [{ tone: 'info', label: t('ui.reports.legend.occ_low') }, { tone: 'primary', label: t('ui.reports.legend.occ_mid') }, { tone: 'violet', label: t('ui.reports.legend.occ_high') }])}
      </div>
      <div class="mt-6 grid gap-6 md:grid-cols-2">
        ${breakdown(t('ui.reports.status_title'), [
          { label: STATUS[0].label, value: a.statuses.booked, tone: STATUS[0].tone },
          { label: STATUS[1].label, value: a.statuses.checked_in, tone: STATUS[1].tone },
          { label: STATUS[2].label, value: a.statuses.checked_out, tone: STATUS[2].tone },
        ])}
        ${breakdown(t('ui.reports.deposit_title'), [
          { label: t('ui.reports.deposit_paid'), value: a.deposits.paid, tone: 'success' },
          { label: t('ui.reports.deposit_unpaid'), value: a.deposits.unpaid, tone: 'warning' },
          { label: t('ui.reports.deposit_none'), value: a.deposits.none, tone: 'neutral' },
        ])}
      </div>
      ${channelCard(a)}
      ${feedbackCard(state.feedback)}`;
  }

  // Guest feedback (D-30): answers guests sent through their link, for bookings that start in the report range.
  function feedbackCard(f, { id = 'feedback', sub = t('ui.reports.feedback_sub') } = {}) {
    if (!f) return '';
    const score = value => t('ui.reports.feedback_score', { n: Number(value).toFixed(1) });
    const percent = (part, whole) => (whole ? Math.round((part / whole) * 100) : 0);
    const header = `<div class="card-header items-start"><div><h2 id="${id}-title" class="card-title">${h(t('ui.reports.feedback_title'))}</h2><p class="text-sm text-ink-muted">${h(sub)}</p></div></div>`;
    if (!f.response_count) {
      return `<section class="card mt-6" aria-labelledby="${id}-title">${header}<div class="card-body">${emptyState({ iconName: 'star', title: t('ui.reports.feedback_empty') })}</div></section>`;
    }
    const topics = [
      ['cleanliness_rating', f.average_cleanliness, 'info'],
      ['service_rating', f.average_service, 'violet'],
      ['facility_rating', f.average_facility, 'success'],
    ];
    const answered = value => iso(new Date(value));
    return `<section class="card mt-6" aria-labelledby="${id}-title">
      ${header}
      <div class="card-body grid gap-6 md:grid-cols-2">
        <dl class="figure-list">
          <div class="figure"><dt>${h(t('ui.reports.feedback_overall'))}</dt><dd>${h(score(f.average_overall))}</dd></div>
          <div class="figure"><dt>${h(t('ui.reports.feedback_responses'))}</dt><dd>${number(f.response_count)} <span class="block text-xs font-normal text-ink-subtle">${h(t('ui.reports.feedback_rate', { n: number(f.response_count), total: number(f.checked_out_count) }))}</span></dd></div>
          <div class="figure"><dt>${h(t('ui.reports.feedback_return'))}</dt><dd>${percent(f.would_return_count, f.would_return_answers)}%</dd></div>
        </dl>
        <section aria-labelledby="${id}-topics-title">
          <h3 id="${id}-topics-title" class="mb-2 text-sm font-medium text-ink-muted">${h(t('ui.reports.feedback_topics'))}</h3>
          <ul class="space-y-3 text-sm">${topics.map(([key, value, tone]) => `<li>
            <div class="flex items-center justify-between gap-3"><span class="text-ink-muted">${h(t(`ui.guest_feedback.q.${key}`))}</span><span class="tabular-nums text-ink">${h(score(value))}</span></div>
            <div class="stack-bar mt-1.5" aria-hidden="true"><span class="tone-${tone}" style="width:${(Number(value) / 5) * 100}%"></span></div>
          </li>`).join('')}</ul>
        </section>
      </div>
      <div class="table-wrap">
        <table class="data-table">
          <caption class="sr-only">${h(t('ui.reports.feedback_answers'))}</caption>
          <thead><tr>
            <th scope="col">${h(t('ui.reports.feedback_answered'))}</th>
            <th scope="col">${h(t('ui.col.guest'))}</th>
            <th scope="col" class="num">${h(t('ui.reports.feedback_overall'))}</th>
            <th scope="col" class="hidden sm:table-cell">${h(t('ui.reports.feedback_comment'))}</th>
          </tr></thead>
          <tbody>${f.items.map(item => `<tr>
            <td class="whitespace-nowrap">${h(thaiDate(answered(item.created_at)))}</td>
            <td><p class="cell-title">${h(item.guest_name)}${item.nickname ? ` <span class="font-normal text-ink-muted">(${h(item.nickname)})</span>` : ''}</p><p class="cell-sub">${h(t('ui.room_label', { name: item.room_name }))} · ${h(shortDate(item.check_in_date))}</p>${item.comment ? `<p class="cell-sub whitespace-pre-line sm:hidden">${h(item.comment)}</p>` : ''}</td>
            <td class="num">${h(score(item.overall_rating))}</td>
            <td class="hidden whitespace-pre-line sm:table-cell">${item.comment ? h(item.comment) : '<span class="text-ink-subtle">—</span>'}</td>
          </tr>`).join('')}</tbody>
        </table>
      </div>
    </section>`;
  }

  // ================= ROOMS =================
  function renderRooms() {
    if (!state.data) return;
    const columns = [
      { key: 'room', label: t('ui.col.room'), className: 'cell-lead', value: r => r.name, cell: r => `<span class="inline-flex items-center gap-3"><span class="room-no">${h(r.name)}</span><span><span class="cell-title block">${h(r.type)}</span><span class="cell-sub block md:hidden">${h(r.zone)}</span></span></span>` },
      { key: 'zone', label: t('ui.col.zone'), mobileHide: true, tabletHide: true, value: r => r.zone, cell: r => h(r.zone) },
      { key: 'price', label: t('ui.col.price'), num: true, value: r => Number(r.price_satang), cell: r => money(r.price_satang) },
      { key: 'capacity', label: t('ui.col.capacity'), num: true, value: r => Number(r.max_guests), cell: r => `${number(r.base_guests)}–${number(r.max_guests)}` },
      { key: 'extra_fee', label: t('ui.col.extra_fee'), num: true, optional: true, tabletHide: true, value: r => Number(r.extra_guest_fee_satang), cell: r => money(r.extra_guest_fee_satang) },
      { key: 'pet', label: t('ui.col.pet'), value: r => (r.is_pet_friendly ? 1 : 0), cell: r => r.is_pet_friendly ? pill('accent', 'paw', t('ui.pet_friendly')) : `<span class="text-ink-subtle">${h(t('ui.no'))}</span>` },
      { key: 'actions', label: t('ui.col.actions'), hideLabel: true, className: 'actions', cell: r => `<span class="inline-flex items-center gap-1">${button({ label: t('ui.edit'), size: 'sm', iconName: 'edit', attributes: { 'data-action': 'edit-room', 'data-id': r.id, 'data-row-primary': true, title: t('ui.edit') } })}${menuTriggerButton({ context: 'room', id: r.id, label: t('ui.rooms.menu', { name: r.name }), size: 'sm' })}</span>` },
    ];
    $('#rooms-list').innerHTML = renderTable({
      state: state.tables.rooms,
      columns,
      rows: state.data.rooms,
      caption: t('ui.rooms.title'),
      empty: `<div class="card">${emptyState({ iconName: 'rooms', title: t('ui.rooms.empty_title'), text: t('ui.rooms.empty_text'), action: button({ label: t('ui.rooms.new'), variant: 'primary', iconName: 'plus', attributes: { 'data-action': 'new-room' } }) })}</div>`,
    });
  }

  // ================= ZONES AND ROOM TYPES =================
  const zoneRank = zone => {
    const index = state.categories?.zones.findIndex(z => z.name === zone) ?? -1;
    return index < 0 ? Number.MAX_SAFE_INTEGER : index;
  };
  const byZoneOrder = names => [...names].sort((a, b) => zoneRank(a) - zoneRank(b) || a.localeCompare(b, 'th'));

  function renderCategories() {
    if (!state.categories) return;
    const order = { key: 'order', label: t('ui.category.order_short'), num: true, optional: true, mobileHide: true, value: x => Number(x.sort_order), cell: x => number(x.sort_order) };
    const used = { key: 'rooms', label: t('ui.col.rooms_using'), num: true, firstDir: 'desc', value: x => Number(x.room_count), cell: x => number(x.room_count) };
    const actions = kind => ({
      key: 'actions', label: t('ui.col.actions'), hideLabel: true, className: 'actions',
      cell: x => `<span class="inline-flex items-center gap-1">${button({ label: t('ui.edit'), size: 'sm', iconName: 'edit', attributes: { 'data-action': `edit-${kind}`, 'data-id': x.id, 'data-row-primary': true, title: t('ui.edit') } })}${menuTriggerButton({ context: kind, id: x.id, label: t(`ui.${kind}s.menu`, { name: x.name }), size: 'sm' })}</span>`,
    });
    const empty = kind => `<div class="card">${emptyState({ iconName: kind === 'zone' ? 'roomMap' : 'rooms', title: t(`ui.${kind}s.empty_title`), text: t(`ui.${kind}s.empty_text`), action: button({ label: t(`ui.${kind}s.new`), variant: 'primary', iconName: 'plus', attributes: { 'data-action': `new-${kind}` } }) })}</div>`;

    $('#zone-list').innerHTML = renderTable({
      state: state.tables.zones,
      columns: [
        { key: 'name', label: t('ui.col.zone'), className: 'cell-lead', value: z => z.name, cell: z => `<span class="cell-title">${h(z.name)}</span>` },
        used, order, actions('zone'),
      ],
      rows: state.categories.zones,
      caption: t('ui.zones.title'),
      empty: empty('zone'),
    });
    $('#type-list').innerHTML = renderTable({
      state: state.tables.types,
      columns: [
        { key: 'name', label: t('ui.col.type'), className: 'cell-lead', value: x => x.name, cell: x => `<span class="cell-title">${h(x.name)}</span>${x.is_pet_friendly ? ` <span class="ml-1">${pill('accent', 'paw', t('ui.pet_friendly'))}</span>` : ''}` },
        { key: 'price', label: t('ui.col.price'), num: true, value: x => Number(x.price_satang), cell: x => money(x.price_satang) },
        { key: 'capacity', label: t('ui.col.capacity'), num: true, value: x => Number(x.max_guests), cell: x => `${number(x.base_guests)}–${number(x.max_guests)}` },
        { key: 'extra_fee', label: t('ui.col.extra_fee'), num: true, optional: true, tabletHide: true, mobileHide: true, value: x => Number(x.extra_guest_fee_satang), cell: x => money(x.extra_guest_fee_satang) },
        used, order, actions('type'),
      ],
      rows: state.categories.types,
      caption: t('ui.types.title'),
      empty: empty('type'),
    });
  }

  function openCategory(kind, id = null) {
    const f = $(`#${kind}-form`);
    f.reset();
    clearErrors(f);
    f.elements.id.value = '';
    const list = kind === 'zone' ? state.categories.zones : state.categories.types;
    if (id) {
      const x = list.find(item => item.id === id);
      fillForm(f, kind === 'zone' ? x : { ...x, price: Number(x.price_satang) / 100, extra_guest_fee: Number(x.extra_guest_fee_satang) / 100 });
    } else {
      f.elements.sort_order.value = list.length + 1;
    }
    $(`#${kind}-dialog [data-dialog-title]`).textContent = t(id ? `ui.${kind}s.edit` : `ui.${kind}s.new`);
    f.querySelector('[data-submit-label]').textContent = t(id ? 'ui.save' : `ui.${kind}s.new`);
    resetDirty(f);
    $(`#${kind}-dialog`).showModal();
  }

  /** Room form choices; a value no longer in the list (renamed elsewhere) stays selectable for that room. */
  function categoryOptions(list, selected) {
    const names = list.map(x => x.name);
    if (selected && !names.includes(selected)) names.unshift(selected);
    return names.map(name => `<option value="${h(name)}" ${name === selected ? 'selected' : ''}>${h(name)}</option>`).join('');
  }

  /** Choosing a type fills in its room defaults; staff can still change them. */
  function applyTypeDefaults(form) {
    const type = state.categories?.types.find(x => x.name === form.elements.type.value);
    if (!type) return;
    fillForm(form, {
      price: Number(type.price_satang) / 100,
      extra_guest_fee: Number(type.extra_guest_fee_satang) / 100,
      base_guests: type.base_guests,
      max_guests: type.max_guests,
      is_pet_friendly: type.is_pet_friendly,
    });
  }

  function showRoomSetupTab(name) {
    navigate('rooms');
    selectTab($(`#rooms-tab-${name}`), true);
  }

  // ================= USERS =================
  const ROLE_TONES = { admin: 'primary', front_desk: 'info', housekeeping: 'neutral' };
  const userStatus = u => !u.active
    ? pill('neutral', 'userX', t('ui.users.status.inactive'))
    : u.locked_until ? pill('warning', 'lock', t('ui.users.status.locked')) : pill('success', 'userCheck', t('ui.users.status.active'));

  function renderUsers() {
    if (!isAdmin || !state.users) return;
    $('#user-list').innerHTML = renderTable({
      state: state.tables.users,
      columns: [
        {
          key: 'name', label: t('ui.col.user'), className: 'cell-lead', value: u => u.name,
          cell: u => `<span class="flex items-center gap-3"><span class="avatar" aria-hidden="true">${h([...u.name][0] || '?')}</span><span class="min-w-0"><span class="cell-title block">${h(u.name)}${u.id === state.me ? ` <span class="text-xs font-normal text-ink-subtle">(${h(t('ui.users.you'))})</span>` : ''}</span><span class="cell-sub block truncate">${h(u.email)}</span></span></span>`,
        },
        { key: 'role', label: t('ui.users.role'), value: u => u.role, cell: u => pill(ROLE_TONES[u.role] || 'neutral', '', t(`ui.role.${u.role}`)) },
        { key: 'status', label: t('ui.col.status'), value: u => (u.active ? 0 : 1), cell: userStatus },
        {
          key: 'actions', label: t('ui.col.actions'), hideLabel: true, className: 'actions',
          cell: u => `<span class="inline-flex items-center gap-1">${button({ label: t('ui.edit'), size: 'sm', iconName: 'edit', attributes: { 'data-action': 'edit-user', 'data-id': u.id, 'data-row-primary': true, title: t('ui.edit') } })}${menuTriggerButton({ context: 'user', id: u.id, label: t('ui.users.menu', { name: u.name }), size: 'sm' })}</span>`,
        },
      ],
      rows: state.users,
      caption: t('ui.users.title'),
      empty: '',
    });
  }

  const userMenuItems = u => [
    { action: 'reset-password', id: u.id, label: t('ui.users.reset_title'), icon: 'key' },
    { separator: true },
    u.active
      ? { action: 'deactivate-user', id: u.id, label: u.id === state.me ? t('ui.users.cannot_deactivate_self') : t('ui.users.deactivate'), icon: 'userX', destructive: u.id !== state.me, disabled: u.id === state.me }
      : { action: 'activate-user', id: u.id, label: t('ui.users.activate'), icon: 'userCheck' },
  ];

  function showRoleHint(form) {
    form.querySelector('[data-role-hint]').textContent = t(`ui.users.role_hint.${form.elements.role.value}`);
  }

  function openUser(id = null) {
    const f = $('#user-form');
    f.reset();
    clearErrors(f);
    f.elements.id.value = '';
    const u = id ? state.users.find(x => x.id === id) : null;
    if (u) fillForm(f, u);
    f.querySelector('[data-new-user-only]').hidden = Boolean(u);
    f.querySelectorAll('[data-new-user-only] input').forEach(input => { input.disabled = Boolean(u); });
    // An admin cannot change their own role; the server enforces it too.
    f.elements.role.disabled = u?.id === state.me;
    showRoleHint(f);
    $('#user-dialog [data-dialog-title]').textContent = t(u ? 'ui.users.edit' : 'ui.users.new');
    f.querySelector('[data-submit-label]').textContent = t(u ? 'ui.save' : 'ui.users.new');
    resetDirty(f);
    $('#user-dialog').showModal();
  }

  function openPasswordDialog(kind, id = null) {
    const f = $(`#${kind}-form`);
    f.reset();
    clearErrors(f);
    f.elements.id.value = id || '';
    if (kind === 'reset-password') {
      const u = state.users.find(x => x.id === id);
      $('#reset-password-dialog [data-dialog-sub]').textContent = t('ui.users.reset_for', { name: u?.name || '' });
    }
    resetDirty(f);
    $(`#${kind}-dialog`).showModal();
  }

  // ================= GUESTS =================
  const guestSortKeys = { name: 'name', count: 'count', value: 'value', latest: 'latest' };

  function renderGuests() {
    const q = query('guest-search');
    const needle = q.toLocaleLowerCase('th');
    let list = [...state.data.guests];
    if (needle) list = list.filter(g => [g.name, g.phone].some(v => String(v).toLocaleLowerCase('th').includes(needle)));
    if ($('#regular-only')?.checked) list = list.filter(g => g.is_regular);
    const columns = [
      {
        key: 'name', label: t('ui.col.guest'), className: 'cell-lead', value: g => g.name,
        cell: g => `<span class="flex items-center gap-3"><span class="avatar" aria-hidden="true">${h([...g.name][0] || '?')}</span><span class="min-w-0"><button type="button" class="cell-title text-left hover:underline" data-action="guest-details" data-id="${g.id}" data-row-primary>${highlight(g.name, q)}</button><span class="cell-sub flex flex-wrap items-center gap-1.5">${h(g.customer_type || '')}${g.is_regular ? pill('accent', 'star', t('ui.guest.regular_short')) : ''}</span></span></span>`,
      },
      { key: 'phone', label: t('ui.col.phone'), value: g => g.phone, cell: g => highlight(g.phone, q) },
      { key: 'count', label: t('ui.col.stays'), num: true, firstDir: 'desc', value: g => Number(g.completed_stays), cell: g => number(g.completed_stays) },
      { key: 'nights', label: t('ui.col.nights'), num: true, optional: true, mobileHide: true, tabletHide: true, firstDir: 'desc', value: g => Number(g.total_nights), cell: g => number(g.total_nights) },
      { key: 'value', label: t('ui.col.lifetime'), num: true, firstDir: 'desc', value: g => Number(g.lifetime_value_satang), cell: g => money(g.lifetime_value_satang) },
      { key: 'latest', label: t('ui.col.last_stay'), className: 'whitespace-nowrap', tabletHide: true, firstDir: 'desc', value: g => g.last_stay_date || '', cell: g => g.last_stay_date ? `<time datetime="${g.last_stay_date}">${h(thaiDate(g.last_stay_date))}</time> <span class="cell-sub">${h(t('ui.room_label', { name: g.last_room_name || '' }))}</span>` : '<span class="text-ink-subtle">—</span>' },
    ];
    $('#guest-list').innerHTML = renderTable({
      state: state.tables.guests,
      columns,
      rows: list,
      caption: t('ui.nav.guests'),
      empty: `<div class="card">${emptyState({ iconName: 'guests', title: t('ui.guests.empty_title'), text: t('ui.guests.empty_text'), action: query('guest-search') || $('#regular-only')?.checked ? clearSearchButton('guests') : '' })}</div>`,
    });
    if (guestSortKeys[state.tables.guests.sort]) $('#guest-sort').value = state.tables.guests.sort;
  }

  // ================= NAVIGATION =================
  function navigate(page, updateHash = true) {
    if (!pages[page]) return;
    if (page === 'rooms' && !canManageRooms) page = 'today';
    if (page === 'users' && !isAdmin) page = 'today';
    state.page = page;
    $$('[data-page-panel]').forEach(x => { x.hidden = x.id !== `page-${page}`; });
    // The calendar (the default view) can only scroll to the selected day once its page is visible.
    if (page === 'bookings' && state.bookingView === 'calendar') scrollCalendar();
    $$('.nav-item[data-page], .tab-item[data-page]').forEach(x => {
      const current = x.dataset.page === page;
      x.classList.toggle('active', current);
      if (current) x.setAttribute('aria-current', 'page');
      else x.removeAttribute('aria-current');
    });
    $('#page-title').textContent = t(pages[page][0]);
    $('#page-group').textContent = t(pages[page][1]);
    if (updateHash && window.location.hash !== `#${page}`) history.pushState(null, '', `#${page}`);
  }

  // Scrolls the guide to a topic card (or its top) and moves focus to its heading.
  function showHelpTopic(topic) {
    const target = topic === 'top' ? $('#help-title') : $(`#help-${topic}-title`);
    const card = topic === 'top' ? $('#page-help') : $(`#help-${topic}`);
    if (!target || card?.hidden) return;
    card.scrollIntoView({ block: 'start', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
    target.focus({ preventScroll: true });
  }

  function syncExportLink() {
    const link = $('a[href^="/api/v1/reports/bookings.csv"]');
    if (!link) return;
    link.href = `/api/v1/reports/bookings.csv?${new URLSearchParams({ start: $('#range-start').value, end: $('#range-end').value })}`;
  }

  // ================= COMMAND PALETTE =================
  function renderCommands() {
    const q = ($('#command-search').value || '').trim();
    const needle = q.toLocaleLowerCase('th');
    const menu = [
      ['today', 'today', 'ui.nav.today', 'ui.command.today'],
      ['room-map', 'roomMap', 'ui.nav.room_map', 'ui.command.room_map'],
      ['bookings', 'bookings', 'ui.nav.bookings', 'ui.command.bookings'],
      ['guests', 'guests', 'ui.nav.guests', 'ui.command.guests'],
      ['dashboard', 'reports', 'ui.nav.reports', 'ui.command.reports'],
      ...(canManageRooms ? [['rooms', 'rooms', 'ui.nav.rooms', 'ui.command.rooms']] : []),
      ['help', 'guide', 'ui.nav.help', 'ui.help.command'],
    ].map(([page, iconName, title, detail]) => [page, iconName, t(title), t(detail)])
      .filter(([, , title, detail]) => !needle || `${title} ${detail}`.toLocaleLowerCase('th').includes(needle));
    const stays = state.data.stays.filter(s => !needle || [s.guest_name, s.phone, s.room_name].some(v => String(v || '').toLocaleLowerCase('th').includes(needle))).slice(0, 6);
    const item = (attr, value, iconName, title, detail) => `<button type="button" class="action-menu-item h-auto py-2" data-${attr}="${value}">${icon(iconName, 'text-ink-subtle')}<span class="min-w-0 flex-1"><span class="block truncate font-medium">${title}</span><span class="block truncate text-xs text-ink-subtle">${detail}</span></span></button>`;
    $('#command-results').innerHTML = `
      ${menu.length ? `<p class="action-menu-label">${h(t('ui.command.pages'))}</p>${menu.map(([page, iconName, title, detail]) => item('command-page', page, iconName, highlight(title, q), h(detail))).join('')}` : ''}
      ${stays.length ? `<p class="action-menu-label">${h(t('ui.command.stays'))}</p>${stays.map(s => item('command-stay', s.id, STATUS[Number(s.status)].icon, `${highlight(s.guest_name, q)} · ${h(t('ui.room_label', { name: s.room_name }))}`, `${highlight(s.phone || '', q)} · ${h(STATUS[Number(s.status)].label)}`)).join('')}` : ''}
      ${!menu.length && !stays.length ? `<p class="p-6 text-center text-sm text-ink-muted">${h(t('ui.command.empty'))}</p>` : ''}
      <p class="mt-2 hidden border-t border-line px-2.5 pt-2 text-xs text-ink-subtle sm:block"><kbd>↑</kbd> <kbd>↓</kbd> ${h(t('ui.command.move'))} · <kbd>Enter</kbd> ${h(t('ui.command.open'))} · <kbd>Esc</kbd> ${h(t('ui.close'))}</p>`;
  }

  function openCommand() {
    $('#command-search').value = '';
    renderCommands();
    $('#command-dialog').showModal();
    requestAnimationFrame(() => $('#command-search').focus());
  }

  // ================= FORMS =================
  // Pet types offered in the booking form; "อื่น ๆ" lets staff type the animal, which is what gets stored.
  const PET_OTHER = 'อื่น ๆ';
  const PET_LISTED = ['สุนัข', 'แมว'];
  function syncPetOther(form, focus = false) {
    const other = form.elements.pet_type.value === PET_OTHER;
    $('#booking-pet-other-field').hidden = !other;
    if (!other) form.elements.pet_type_other.value = '';
    else if (focus) form.elements.pet_type_other.focus();
  }

  function fillForm(form, data) {
    for (const [k, v] of Object.entries(data)) {
      const el = form.elements.namedItem(k);
      if (!el || el instanceof RadioNodeList) continue;
      if (el.type === 'checkbox') el.checked = bool(v);
      else el.value = v ?? '';
    }
  }

  const resetDirty = form => { if (form) delete form.dataset.dirty; };

  function clearErrors(form) {
    form.querySelectorAll('[aria-invalid="true"]').forEach(field => field.removeAttribute('aria-invalid'));
    form.querySelectorAll('[data-field-error]').forEach(error => error.remove());
  }

  /** Lists every field error at the top of the form; each item moves focus to its field. Removed with the field errors. */
  function errorSummary(form, shown) {
    const labelOf = field => {
      const label = form.querySelector(`label[for="${field.id}"]`) ?? field.closest('label');
      if (!label) return field.name;
      const copy = label.cloneNode(true);
      copy.querySelectorAll('.req, .sr-only, input').forEach(x => x.remove());
      return copy.textContent.trim();
    };
    const summary = document.createElement('div');
    summary.className = 'alert tone-danger mb-5';
    summary.dataset.fieldError = '';
    summary.setAttribute('role', 'alert');
    summary.tabIndex = -1;
    summary.innerHTML = `${icon('error')}<div class="min-w-0"><p class="font-medium">${h(t('ui.form.error_summary', { n: shown.length }))}</p><ul class="mt-1 space-y-0.5">${shown.map(([field, message]) => `<li><button type="button" class="text-left underline underline-offset-2 hover:no-underline" data-focus-field="${h(field.name)}">${h(labelOf(field))}: ${h(message)}</button></li>`).join('')}</ul></div>`;
    (form.querySelector('.dialog-body') ?? form).prepend(summary);
    return summary;
  }

  function roomOptions(selected = '') {
    return state.data.rooms.map(r => `<option value="${r.id}" ${r.id === selected ? 'selected' : ''}>${h(t('ui.booking.room_option', { name: r.name, zone: r.zone, price: money(r.price_satang) }))}</option>`).join('');
  }

  function openBooking(id = null, roomId = null, presetMode = 'overnight') {
    const f = $('#booking-form');
    f.reset();
    clearErrors(f);
    f.elements.id.value = '';
    f.elements.room_id.innerHTML = roomOptions(roomId || '');
    const tomorrow = new Date(`${state.data.today}T00:00:00`);
    tomorrow.setDate(tomorrow.getDate() + 1);
    f.elements.check_in_date.value = state.data.today;
    f.elements.check_out_date.value = iso(tomorrow);
    f.elements.guests.value = 2;
    f.elements.start_time.value = nowTime();
    f.elements.short_price.value = SHORT_PRICE;
    let mode = presetMode;
    if (id) {
      const s = state.data.stays.find(x => x.id === id);
      mode = isShortStay(s) ? 'short' : 'overnight';
      fillForm(f, { ...s, id: s.id, deposit_amount: Number(s.deposit_amount_satang) / 100, discount_amount: Number(s.discount_amount_satang) / 100, check_in_now: Number(s.status) === 1 });
      if (mode === 'short') {
        f.elements.short_price.value = Number(s.short_price_satang ?? SHORT_PRICE * 100) / 100;
        f.elements.check_out_date.value = iso(tomorrow);
      }
      f.elements.room_id.innerHTML = roomOptions(s.room_id);
      if (s.pet_type && !PET_LISTED.includes(s.pet_type)) {
        f.elements.pet_type.value = PET_OTHER;
        f.elements.pet_type_other.value = s.pet_type;
      }
    }
    syncPetOther(f);
    setBookingMode(f, mode);
    $('#booking-dialog [data-dialog-title]').textContent = t(id ? 'ui.booking.edit' : 'ui.booking.new');
    f.querySelector('[data-submit-label]').textContent = t(id ? 'ui.save' : 'ui.booking.new');
    $('#booking-receipt').href = id ? `/receipt?stay=${encodeURIComponent(id)}` : '/receipt';
    resetIdPhoto(id);
    updatePrice();
    resetDirty(f);
    $('#booking-dialog').showModal();
  }

  // "ค้างคืน" or "พักชั่วคราว": the short mode hides the check-out date, extra bed, pets and deposit (the server ignores them too).
  function setBookingMode(f, mode) {
    f.elements.stay_mode.value = mode;
    const short = mode === 'short';
    for (const item of f.querySelectorAll('[data-booking-mode]')) item.setAttribute('aria-pressed', String(item.dataset.bookingMode === mode));
    for (const el of f.querySelectorAll('[data-overnight-only]')) el.hidden = short;
    if (short) $('#booking-pet-other-field').hidden = true;
    else syncPetOther(f);
    f.querySelector('[data-short-only]').hidden = !short;
    f.elements.check_out_date.required = !short;
    f.elements.start_time.required = short;
  }

  function updatePrice() {
    const f = $('#booking-form');
    const room = state.data.rooms.find(r => r.id === f.elements.room_id.value);
    if (!room) {
      $('#price-preview').innerHTML = `<p class="text-sm text-ink-muted">${h(t('ui.price.choose_room'))}</p>`;
      return;
    }
    if (f.elements.stay_mode.value === 'short') {
      const stay = state.data.stays.find(x => x.id === f.elements.id.value);
      const base = Math.round(Number(f.elements.short_price.value || 0) * 100);
      const extension = isShortStay(stay) ? Number(stay.extension_fee_satang || 0) : 0;
      const discount = Number(f.elements.discount_amount.value || 0) * 100;
      const net = Math.max(0, base + extension - discount);
      const line = (label, value, cls = 'text-ink') => `<div class="flex items-baseline justify-between gap-4"><dt class="text-ink-muted">${h(label)}</dt><dd class="tabular-nums ${cls}">${value}</dd></div>`;
      const hours = isShortStay(stay) ? Number(stay.duration_hours || SHORT_HOURS) : SHORT_HOURS;
      $('#price-preview').innerHTML = `
        <h3 class="mb-3 text-sm font-semibold text-ink">${h(t('ui.price.title'))}</h3>
        <dl class="space-y-1.5 text-sm">
          ${line(t('ui.short.price_line', { hours }), money(base))}
          ${extension ? line(t('ui.short.extended_value', { n: stay.extension_hours, amount: '' }).trim(), money(extension)) : ''}
          ${discount ? line(t('ui.price.discount'), `−${money(discount)}`, 'text-success') : ''}
        </dl>
        <div class="mt-3 flex items-baseline justify-between border-t border-line pt-3"><span class="font-semibold text-ink">${h(t('ui.price.net'))}</span><span class="text-lg font-semibold tabular-nums text-ink">${money(net)}</span></div>`;
      return;
    }
    const count = nights(f.elements.check_in_date.value, f.elements.check_out_date.value);
    const guests = Number(f.elements.guests.value || 1);
    const base = Number(room.price_satang) * count;
    const extraGuests = Math.max(0, guests - room.base_guests) * Number(room.extra_guest_fee_satang) * count;
    const extraBed = f.elements.extra_bed.checked ? 20000 : 0;
    const pet = Number(f.elements.pet_count.value) > 0 ? 20000 * count : 0;
    const discount = Number(f.elements.discount_amount.value || 0) * 100;
    const net = Math.max(0, base + extraGuests + extraBed + pet - discount);
    const deposit = f.elements.deposit_paid.checked ? Number(f.elements.deposit_amount.value || 0) * 100 : 0;
    const row = (label, value, cls = 'text-ink') => `<div class="flex items-baseline justify-between gap-4"><dt class="text-ink-muted">${h(label)}</dt><dd class="tabular-nums ${cls}">${value}</dd></div>`;
    $('#price-preview').innerHTML = `
      <h3 class="mb-3 text-sm font-semibold text-ink">${h(t('ui.price.title'))}</h3>
      <dl class="space-y-1.5 text-sm">
        ${row(t('ui.price.room', { nights: count, rate: money(room.price_satang) }), money(base))}
        ${extraGuests ? row(t('ui.price.extra_guests', { n: guests - room.base_guests }), money(extraGuests)) : ''}
        ${extraBed ? row(t('ui.price.extra_bed'), money(extraBed)) : ''}
        ${pet ? row(t('ui.price.pet', { n: f.elements.pet_count.value }), money(pet)) : ''}
        ${discount ? row(t('ui.price.discount'), `−${money(discount)}`, 'text-success') : ''}
      </dl>
      <div class="mt-3 flex items-baseline justify-between border-t border-line pt-3"><span class="font-semibold text-ink">${h(t('ui.price.net'))}</span><span class="text-lg font-semibold tabular-nums text-ink">${money(net)}</span></div>
      <div class="mt-1 flex items-baseline justify-between text-sm"><span class="text-ink-muted">${h(t(f.elements.deposit_paid.checked ? 'ui.price.deposit_paid' : 'ui.price.deposit_unpaid', { amount: money(deposit) }))}</span><span class="font-medium tabular-nums text-ink">${h(t('ui.price.balance', { amount: money(Math.max(0, net - deposit)) }))}</span></div>`;
  }

  function openRoom(id = null) {
    const f = $('#room-form');
    f.reset();
    clearErrors(f);
    f.elements.id.value = '';
    const r = id ? state.data.rooms.find(x => x.id === id) : null;
    f.elements.zone.innerHTML = categoryOptions(state.categories?.zones ?? [], r?.zone);
    f.elements.type.innerHTML = categoryOptions(state.categories?.types ?? [], r?.type);
    if (r) fillForm(f, { ...r, price: Number(r.price_satang) / 100, extra_guest_fee: Number(r.extra_guest_fee_satang) / 100 });
    else applyTypeDefaults(f);
    $('#room-dialog [data-dialog-title]').textContent = t(id ? 'ui.room.edit' : 'ui.rooms.new');
    f.querySelector('[data-submit-label]').textContent = t(id ? 'ui.save' : 'ui.rooms.new');
    resetDirty(f);
    $('#room-dialog').showModal();
  }

  function openGuest(id) {
    const g = state.data.guests.find(x => x.id === id);
    const f = $('#guest-form');
    f.reset();
    clearErrors(f);
    fillForm(f, g);
    const history = state.data.stays.filter(s => s.guest_id === id);
    state.files = attachmentsOf(history.map(s => s.id));

    $('#guest-head').innerHTML = `
      <span class="avatar avatar-lg" aria-hidden="true">${h([...g.name][0] || '?')}</span>
      <div class="min-w-0">
        <h2 id="guest-dialog-title" class="dialog-title truncate">${h(g.name)}</h2>
        <p class="dialog-sub">${h(g.phone)}${g.customer_type ? ` · ${h(g.customer_type)}` : ''}</p>
        ${g.is_regular ? `<p class="mt-1.5">${pill('accent', 'star', t('ui.guest.regular_short'))}</p>` : ''}
      </div>`;

    $('#guest-stats').innerHTML = `
      <div class="kpi-strip grid-cols-2 sm:grid-cols-4">
        ${kpi(t('ui.guest.completed'), number(g.completed_stays), t('ui.guest.completed_sub'), 'check')}
        ${kpi(t('ui.guest.nights'), number(g.total_nights), t('ui.guest.nights_sub'), 'bed')}
        ${kpi(t('ui.guest.lifetime'), money(g.lifetime_value_satang), t('ui.guest.lifetime_sub'), 'money')}
        ${kpi(t('ui.guest.discounts'), money(g.total_discount_satang), t('ui.guest.discounts_sub'), 'discount')}
      </div>
      ${g.completed_stays >= 3 && !g.is_regular ? `<div class="alert tone-accent mt-4">${icon('star')}<span>${h(t('ui.guest.suggest_regular'))}</span></div>` : ''}`;

    $('#guest-history').innerHTML = history.length ? `<ul class="divide-y divide-line rounded-lg border border-line">${history.map(s => `
      <li class="flex flex-wrap items-center gap-3 px-4 py-3">
        <span class="room-no">${h(s.room_name)}</span>
        <span class="min-w-0 flex-1"><span class="block text-sm text-ink"><time datetime="${s.check_in_date}">${h(thaiDate(s.check_in_date))}</time> – <time datetime="${s.check_out_date}">${h(thaiDate(s.check_out_date))}</time></span><span class="cell-sub">${h(stayLength(s))} · ${money(s.total_amount_satang)}</span></span>
        ${statusPill(s.status)}
      </li>`).join('')}</ul>` : emptyState({ iconName: 'bookings', title: t('ui.guest.no_stays') });

    const notes = [
      g.customer_note ? { tone: 'accent', title: t('ui.guest.note'), text: g.customer_note } : null,
      g.preferences ? { tone: 'primary', title: t('ui.guest.preferences'), text: g.preferences } : null,
      ...history.filter(s => s.note).map(s => ({ tone: STATUS[Number(s.status)].tone, title: `${t('ui.room_label', { name: s.room_name })} · ${thaiDate(s.check_in_date)}`, text: s.note })),
    ].filter(Boolean);
    $('#guest-notes').innerHTML = notes.length
      ? `<ol class="timeline">${notes.map(n => `<li class="timeline-item tone-${n.tone}"><p class="text-sm font-medium text-ink">${h(n.title)}</p><p class="mt-0.5 whitespace-pre-line text-sm text-ink-muted">${h(n.text)}</p></li>`).join('')}</ol>`
      : emptyState({ iconName: 'note', title: t('ui.guest.no_notes') });

    $('#guest-files').innerHTML = state.files.length
      ? `<div class="file-grid">${state.files.map((file, index) => `
        <button type="button" class="file-tile" data-file-index="${index}" aria-label="${h(t('ui.files.open', { name: file.original_name }))}">
          <span class="file-thumb">${isImage(file) ? `<img src="/files/${file.id}" alt="" loading="lazy" width="320" height="240">` : icon('file', 'h-8 w-8')}</span>
          <span class="file-name">${h(file.original_name)}</span>
        </button>`).join('')}</div>`
      : emptyState({ iconName: 'attachment', title: t('ui.files.empty') });

    selectTab($('#guest-tab-overview'));
    resetDirty(f);
    $('#guest-dialog').showModal();
  }

  // ================= ID CARD PHOTO (booking form) =================
  // The photo is shrunk in the browser, previewed, and uploaded after the booking itself has been saved.
  function resetIdPhoto(stayId = null) {
    const f = $('#booking-form');
    state.idPhotoDraft = null;
    state.idPhotoRemoved = false;
    const saved = stayId ? state.idPhotos.get(stayId) : null;
    showIdPhoto(saved ? `/files/id-photo/${stayId}?v=${encodeURIComponent(saved.created_at)}` : null);
    f.querySelector('[data-id-photo-status]').textContent = saved
      ? [t('ui.id_photo.stored', { size: fileSize(saved.size_bytes) }), saved.delete_after ? t('ui.id_photo.deleted_on', { date: thaiDate(saved.delete_after) }) : ''].filter(Boolean).join(' · ')
      : t('ui.id_photo.none');
  }

  function showIdPhoto(src) {
    const f = $('#booking-form');
    const thumb = f.querySelector('[data-action="view-id-photo"]');
    thumb.hidden = !src;
    f.querySelector('[data-id-photo-preview]').src = src || '';
    f.querySelector('[data-action="remove-id-photo"]').hidden = !src;
    f.querySelector('[data-id-photo-pick]').textContent = t(src ? 'ui.id_photo.retake' : 'ui.id_photo.take');
  }

  async function pickIdPhoto(input) {
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;
    const f = $('#booking-form');
    const status = f.querySelector('[data-id-photo-status]');
    status.textContent = t('ui.id_photo.shrinking');
    try {
      const shrunk = await shrinkImage(file);
      state.idPhotoDraft = { ...shrunk, url: await dataUrl(shrunk.blob) };
      state.idPhotoRemoved = false;
      showIdPhoto(state.idPhotoDraft.url);
      status.textContent = t('ui.id_photo.shrunk', { from: fileSize(file.size), to: fileSize(shrunk.blob.size), width: shrunk.width, height: shrunk.height });
      f.dataset.dirty = 'true';
    } catch {
      status.textContent = t('ui.id_photo.unreadable');
    }
  }

  async function saveIdPhoto(stayId) {
    try {
      if (state.idPhotoDraft) {
        const body = new FormData();
        body.append('file', state.idPhotoDraft.blob, state.idPhotoDraft.name);
        await api(`/api/v1/stays/${stayId}/id-photo`, { method: 'POST', body });
      } else if (state.idPhotoRemoved && state.idPhotos.has(stayId)) {
        await api(`/api/v1/stays/${stayId}/id-photo`, { method: 'DELETE' });
      }
      state.idPhotoDraft = null;
      state.idPhotoRemoved = false;
    } catch (e) {
      // The booking is saved either way; say so and let staff attach the photo again.
      toast(`${t('ui.id_photo.upload_failed')} · ${e.message}`, 'error');
    }
  }

  const dataUrl = blob => new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result);
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(blob);
  });

  function viewIdPhoto(stayId, src = `/files/id-photo/${stayId}`) {
    const s = state.data.stays.find(x => x.id === stayId);
    state.files = [];
    $('#file-dialog-title').textContent = `${t('ui.id_photo.label')}${s ? ` · ${s.guest_name}` : ''}`;
    $('#file-dialog-download').href = src;
    $('#file-dialog-body').innerHTML = `<img class="viewer-img" src="${src}" alt="${h(t('ui.id_photo.label'))}">`;
    $$('[data-file-step]').forEach(b => { b.hidden = true; });
    if (!$('#file-dialog').open) $('#file-dialog').showModal();
  }

  function showFile(index) {
    if (!state.files.length) return;
    state.fileIndex = (index + state.files.length) % state.files.length;
    const file = state.files[state.fileIndex];
    $('#file-dialog-title').textContent = `${file.original_name} · ${fileSize(file.size_bytes)}`;
    $('#file-dialog-download').href = `/files/${file.id}`;
    $('#file-dialog-body').innerHTML = isImage(file)
      ? `<img class="viewer-img" src="/files/${file.id}" alt="${h(file.original_name)}">`
      : emptyState({ iconName: 'file', title: file.original_name, text: t('ui.files.preview_unavailable'), action: `<a class="btn btn-primary" href="/files/${file.id}">${icon('download')}<span>${h(t('ui.files.download'))}</span></a>` });
    $$('[data-file-step]').forEach(b => { b.hidden = state.files.length < 2; });
    if (!$('#file-dialog').open) $('#file-dialog').showModal();
  }

  /** The guest's feedback link and QR code for a checked-out booking (D-30). */
  async function openFeedbackLink(id) {
    const s = state.data.stays.find(x => x.id === id);
    try {
      const link = await api(`/api/v1/stays/${id}/feedback-link`);
      $('#feedback-link-subtitle').textContent = s ? `${t('ui.room_label', { name: s.room_name })} · ${s.guest_name}` : '';
      $('#feedback-link-qr').src = link.qr_png;
      $('#feedback-link-url').value = link.url;
      $('#feedback-link-open').href = link.url;
      $('#feedback-link-status').hidden = !link.submitted;
      $('#feedback-link-dialog').showModal();
    } catch (error) {
      toast(Object.values(error.errors || {})[0] || error.message, 'error');
    }
  }

  /** The clipboard API needs a secure context; on the resort LAN (plain HTTP) select-and-copy is the fallback. */
  async function copyFeedbackLink() {
    const input = $('#feedback-link-url');
    try {
      await navigator.clipboard.writeText(input.value);
    } catch {
      input.select();
      document.execCommand('copy');
    }
    toast(t('ui.feedback_link.copied'));
  }

  function openAction(action, id) {
    const s = state.data.stays.find(x => x.id === id);
    const f = $('#action-form');
    f.reset();
    clearErrors(f);
    f.elements.stay_id.value = id;
    f.elements.action.value = action;
    $('#action-title').textContent = t(`ui.action.${action}_title`);
    $('#action-subtitle').textContent = `${t('ui.room_label', { name: s.room_name })} · ${s.guest_name}`;
    f.querySelector('[data-submit-label]').textContent = t(`ui.action.${action}_submit`);
    const check = (name, label) => `<label class="check-row"><input type="checkbox" name="${name}" checked class="form-checkbox check"><span>${h(label)}</span></label>`;
    const fields = {
      checkout: `
        <p class="text-sm text-ink-muted">${h(t('ui.checkout.intro'))}</p>
        <fieldset class="space-y-2"><legend class="sr-only">${h(t('ui.checkout.legend'))}</legend>
          ${check('key_returned', t('ui.checkout.key'))}
          ${check('room_clean', t('ui.checkout.clean'))}
          ${check('equipment_complete', t('ui.checkout.equipment'))}
          ${check('no_damage', t('ui.checkout.no_damage'))}
          ${check('minibar_checked', t('ui.checkout.minibar'))}
        </fieldset>
        <div><label class="label" for="inspection-note">${h(t('ui.checkout.note'))}</label><textarea id="inspection-note" class="field" name="inspection_note" rows="3" aria-describedby="inspection-note-hint"></textarea><p id="inspection-note-hint" class="hint">${h(t('ui.checkout.note_hint'))}</p></div>`,
      extend: `
        <div><label class="label" for="extend-date">${h(t('ui.extend.date'))}<span class="req" aria-hidden="true">*</span></label><input id="extend-date" class="field" type="date" name="check_out_date" min="${s.check_out_date}" value="${s.check_out_date}" required aria-describedby="extend-hint"><p id="extend-hint" class="hint">${h(t('ui.extend.hint', { date: thaiDate(s.check_out_date) }))}</p></div>
        <div><label class="label" for="extend-discount">${h(t('ui.extend.discount'))}</label><input id="extend-discount" class="field num" type="number" name="discount_amount" min="0" value="${Number(s.discount_amount_satang) / 100}" inputmode="decimal"></div>`,
      'extend-time': `
        <p class="text-sm text-ink-muted">${h(t('ui.short.extend_intro', { window: isShortStay(s) ? shortWindow(s) : '' }))}</p>
        <div class="extend-quick" role="group" aria-label="${h(t('ui.short.extend_quick'))}">${[1, 2, 3].map(n => `<button type="button" class="btn btn-secondary" data-action="extend-hours" data-hours="${n}">+${h(t('ui.short.hours_short', { n }))}</button>`).join('')}</div>
        <div class="form-grid">
          <div><label class="label" for="extend-hours">${h(t('ui.short.extend_hours'))}<span class="req" aria-hidden="true">*</span></label><input id="extend-hours" class="field num" type="number" name="hours" min="1" max="24" value="1" required inputmode="numeric"></div>
          <div><label class="label" for="extend-fee">${h(t('ui.short.extend_fee'))}</label><input id="extend-fee" class="field num" type="number" name="fee" min="0" step="0.01" value="0" inputmode="decimal" aria-describedby="extend-fee-hint"><p id="extend-fee-hint" class="hint">${h(t('ui.short.extend_fee_hint'))}</p></div>
        </div>
        <p class="extend-preview" data-extend-preview aria-live="polite"></p>`,
      upload: `
        <div><label class="label" for="upload-file">${h(t('ui.upload.file'))}<span class="req" aria-hidden="true">*</span></label><input id="upload-file" class="field" type="file" name="file" accept="image/jpeg,image/png,image/webp,application/pdf" required aria-describedby="upload-hint"><p id="upload-hint" class="hint">${h(t('ui.upload.hint'))}</p></div>
        <p id="upload-selected" class="text-sm text-ink-muted" aria-live="polite"></p>
        <div id="upload-progress" class="progress" hidden></div>`,
    };
    $('#action-fields').innerHTML = fields[action] || '';
    if (action === 'extend-time') updateExtendPreview(f);
    resetDirty(f);
    $('#action-dialog').showModal();
  }

  // The new end time and net total while staff choose the hours and the charge.
  function updateExtendPreview(f) {
    const s = state.data.stays.find(x => x.id === f.elements.stay_id.value);
    const out = f.querySelector('[data-extend-preview]');
    if (!s || !out) return;
    const hours = Math.max(0, Math.trunc(Number(f.elements.hours.value || 0)));
    const fee = Math.round(Math.max(0, Number(f.elements.fee.value || 0)) * 100);
    const end = shortEnd({ ...s, extension_hours: Number(s.extension_hours || 0) + hours });
    out.textContent = t('ui.short.extend_preview', { end, total: money(Number(s.total_amount_satang) + fee) });
  }

  function confirmAction({ title, message, confirmLabel = t('ui.confirm'), destructive = false }) {
    const dialog = $('#confirm-dialog');
    const accept = dialog.querySelector('[data-confirm-accept]');
    const cancel = dialog.querySelector('[data-confirm-cancel]');
    $('#confirm-title').textContent = title;
    $('#confirm-message').textContent = message;
    $('#confirm-icon').className = `flex h-10 w-10 shrink-0 items-center justify-center rounded-full ${destructive ? 'bg-danger-subtle text-danger' : 'bg-primary-subtle text-primary'}`;
    $('#confirm-icon').innerHTML = icon(destructive ? 'warning' : 'info', 'h-5 w-5');
    accept.textContent = confirmLabel;
    accept.className = `btn ${destructive ? 'btn-danger' : 'btn-primary'}`;

    return new Promise(resolve => {
      const finish = result => {
        dialog.close();
        accept.removeEventListener('click', onAccept);
        cancel.removeEventListener('click', onCancel);
        dialog.removeEventListener('cancel', onCancel);
        dialog.removeEventListener('click', onBackdrop);
        resolve(result);
      };
      const onAccept = () => finish(true);
      const onCancel = event => {
        if (event?.type === 'cancel' && event.target !== dialog) return;
        event?.preventDefault();
        finish(false);
      };
      const onBackdrop = event => {
        if (event.target === dialog) finish(false);
      };
      accept.addEventListener('click', onAccept);
      cancel.addEventListener('click', onCancel);
      dialog.addEventListener('cancel', onCancel);
      dialog.addEventListener('click', onBackdrop);
      dialog.showModal();
      requestAnimationFrame(() => (destructive ? cancel : accept).focus());
    });
  }

  /** Closes a dialog, asking first when its form has unsaved changes. */
  async function requestClose(dialog) {
    const form = dialog.querySelector('form[data-guard]');
    if (form?.dataset.dirty) {
      const discard = await confirmAction({ title: t('ui.unsaved.title'), message: t('ui.unsaved.message'), confirmLabel: t('ui.unsaved.discard'), destructive: true });
      if (!discard) return;
    }
    resetDirty(form);
    dialog.close();
  }

  async function mutate(path, method, body, form = null, { after, saved = t('ui.toast.saved') } = {}) {
    const submit = form?.querySelector('[type="submit"]');
    if (form) clearErrors(form);
    setButtonLoading(submit, true);
    try {
      const result = await api(path, { method, body: body instanceof FormData ? body : JSON.stringify(body || {}) });
      if (after) await after(result);
      toast(saved);
      $$('form[data-guard]').forEach(resetDirty);
      $$('dialog[open]').forEach(d => d.close());
      await load(false);
      return true;
    } catch (e) {
      let first = null;
      const shown = [];
      for (const [name, message] of Object.entries(e.errors || {})) {
        const field = form?.elements.namedItem(name);
        if (!field || field instanceof RadioNodeList) continue;
        field.setAttribute('aria-invalid', 'true');
        const error = document.createElement('p');
        error.dataset.fieldError = '';
        error.className = 'field-error';
        error.id = `${field.id || name}-error`;
        error.innerHTML = `${icon('error')}<span>${h(message)}</span>`;
        (field.closest('.check-row') || field).insertAdjacentElement('afterend', error);
        field.setAttribute('aria-describedby', [field.getAttribute('aria-describedby'), error.id].filter(Boolean).join(' '));
        first ??= field;
        shown.push([field, message]);
      }
      // Several errors: focus a summary that links to each field; one error: focus the field itself.
      shown.sort(([a], [b]) => (a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1));
      if (shown.length > 1) errorSummary(form, shown).focus();
      else first?.focus();
      toast(form ? e.message : [e.message, ...Object.values(e.errors || {})].join(' · '), 'error');
      return false;
    } finally {
      setButtonLoading(submit, false);
    }
  }

  // ================= EVENTS =================
  const tableOf = name => state.tables[name];

  document.addEventListener('click', async e => {
    const b = e.target.closest('button, a');
    if (!b) {
      const dialog = e.target.closest('dialog');
      if (dialog && e.target === dialog && dialog.id !== 'confirm-dialog') requestClose(dialog);
      return;
    }
    if (b.dataset.focusField) {
      b.closest('form')?.elements.namedItem(b.dataset.focusField)?.focus();
      return;
    }

    if (b.dataset.menuTrigger) {
      const context = b.dataset.menuTrigger;
      const source = { stay: state.data.stays, room: state.data.rooms, zone: state.categories?.zones, type: state.categories?.types, user: state.users }[context] ?? [];
      const item = source.find(x => x.id === b.dataset.id);
      const items = { stay: stayMenuItems, room: roomMenuItems, zone: x => categoryMenuItems('zone', x), type: x => categoryMenuItems('type', x), user: userMenuItems }[context];
      if (item && items) openDropdownMenu(b, items(item), b.getAttribute('aria-label') ?? b.title);
      return;
    }
    if (b.dataset.columns) {
      const table = tableOf(b.dataset.columns);
      openDropdownMenu(b, columnMenuItems(table, table.columns || []), t('ui.table.columns'));
      return;
    }
    if (b.dataset.allColumns) {
      const table = tableOf(b.dataset.allColumns);
      table.allColumns = !table.allColumns;
      saveColumns(table);
      render();
      return;
    }
    if (b.dataset.columnToggle) {
      const table = tableOf(b.dataset.table);
      if (table.hidden.has(b.dataset.columnToggle)) table.hidden.delete(b.dataset.columnToggle);
      else table.hidden.add(b.dataset.columnToggle);
      saveColumns(table);
      render();
      return;
    }

    if (b.closest('.action-menu')) closeDropdownMenu();

    if (b.dataset.helpTopic) {
      showHelpTopic(b.dataset.helpTopic);
      return;
    }
    if (b.dataset.action === 'open-help') {
      const topic = HELP_TOPICS[state.page] || 'top';
      b.closest('dialog')?.close();
      navigate('help');
      showHelpTopic(topic);
      return;
    }
    if (b.dataset.page) {
      b.closest('dialog')?.close();
      navigate(b.dataset.page);
      if (b.matches('.nav-item, .tab-item')) $('#main').focus({ preventScroll: true });
    }
    if (b.hasAttribute('data-close')) {
      const dialog = b.closest('dialog');
      if (dialog) requestClose(dialog);
    }
    if (b.dataset.commandPage) {
      $('#command-dialog').close();
      navigate(b.dataset.commandPage);
    }
    if (b.dataset.commandStay) {
      $('#command-dialog').close();
      showStay(b.dataset.commandStay);
    }
    if (b.dataset.sort) {
      const table = tableOf(b.dataset.table);
      toggleSort(table, table.columns || [], b.dataset.sort);
      if (b.dataset.table === 'guests' && guestSortKeys[b.dataset.sort]) $('#guest-sort').value = b.dataset.sort;
      render();
      $(`[data-sort="${b.dataset.sort}"][data-table="${b.dataset.table}"]`)?.focus();
    }
    if (b.dataset.tablePage) {
      const table = tableOf(b.dataset.table);
      table.page += Number(b.dataset.tablePage);
      render();
    }
    if (b.dataset.stayStatus !== undefined) {
      $('#stay-status').value = b.dataset.stayStatus;
      state.tables.bookings.page = 1;
      renderBookings();
    }
    if (b.dataset.roomState !== undefined) {
      state.roomState = b.dataset.roomState;
      renderRoomMap();
    }
    if (b.dataset.roomZone !== undefined) {
      state.roomZone = b.dataset.roomZone;
      renderRoomMap();
    }
    if (b.dataset.toggleTable) {
      const panel = $(`#${b.dataset.toggleTable}`);
      panel.hidden = !panel.hidden;
      b.setAttribute('aria-expanded', String(!panel.hidden));
      b.textContent = t(panel.hidden ? 'ui.reports.show_table' : 'ui.reports.hide_table');
    }
    if (b.dataset.fileIndex !== undefined) showFile(Number(b.dataset.fileIndex));
    if (b.dataset.fileStep) showFile(state.fileIndex + Number(b.dataset.fileStep));

    const a = b.dataset.action;
    const id = b.dataset.id;
    if (a && a !== 'stay-summary' && b.closest('#stay-summary-dialog')) $('#stay-summary-dialog').close();
    if (a === 'stay-summary') openStaySummary(id);
    if (a === 'new-booking') openBooking(null, id);
    if (a === 'pick-id-photo') $('#booking-id-photo').click();
    if (a === 'pick-id-photo-gallery') $('#booking-id-photo-gallery').click();
    if (a === 'remove-id-photo') {
      state.idPhotoDraft = null;
      state.idPhotoRemoved = true;
      showIdPhoto(null);
      b.closest('form').querySelector('[data-id-photo-status]').textContent = t('ui.id_photo.will_remove');
      b.closest('form').dataset.dirty = 'true';
    }
    if (a === 'view-id-photo') {
      if (b.closest('#booking-form')) viewIdPhoto($('#booking-form').elements.id.value, b.querySelector('img').src);
      else viewIdPhoto(id);
    }
    if (a === 'clear-search') {
      if (b.dataset.list === 'bookings') {
        $('#stay-search').value = '';
        $('#stay-status').value = '';
        renderBookings();
        $('#stay-search').focus();
      } else {
        $('#guest-search').value = '';
        if ($('#regular-only')) $('#regular-only').checked = false;
        renderGuests();
        $('#guest-search').focus();
      }
    }
    if (a === 'command') {
      b.closest('dialog')?.close();
      openCommand();
    }
    if (a === 'mobile-more') $('#mobile-more-dialog').showModal();
    if (a === 'retry-load') load().catch(showLoadFailure);
    if (a === 'edit-booking') openBooking(id);
    if (a === 'new-room') openRoom();
    if (a === 'edit-room') openRoom(id);
    if (a === 'new-user') openUser();
    if (a === 'edit-user') openUser(id);
    if (a === 'reset-password') openPasswordDialog('reset-password', id);
    if (a === 'wipe-bookings') {
      const f = $('#wipe-form');
      f.reset();
      clearErrors(f);
      $('#wipe-dialog').showModal();
    }
    if (a === 'change-password') {
      b.closest('dialog')?.close();
      openPasswordDialog('account-password');
    }
    if (a === 'deactivate-user' || a === 'activate-user') {
      const u = state.users.find(x => x.id === id);
      const active = a === 'activate-user';
      const confirmed = active || await confirmAction({
        title: t('ui.confirm.deactivate_user_title'),
        message: t('ui.confirm.deactivate_user_message', { name: u?.name || '' }),
        confirmLabel: t('ui.users.deactivate'),
        destructive: true,
      });
      if (confirmed && u) await mutate(`/api/v1/users/${id}`, 'PUT', { name: u.name, email: u.email, role: u.role, active });
    }
    if (a === 'new-zone') openCategory('zone');
    if (a === 'edit-zone') openCategory('zone', id);
    if (a === 'new-type') openCategory('type');
    if (a === 'edit-type') openCategory('type', id);
    if (a === 'manage-categories') {
      const dialog = b.closest('dialog');
      if (dialog) await requestClose(dialog);
      if (!dialog?.open) showRoomSetupTab('zones');
    }
    if (a === 'delete-zone' || a === 'delete-type') {
      const kind = a.slice('delete-'.length);
      const item = (kind === 'zone' ? state.categories.zones : state.categories.types).find(x => x.id === id);
      const confirmed = await confirmAction({
        title: t(`ui.confirm.delete_${kind}_title`),
        message: t(`ui.confirm.delete_${kind}_message`, { name: item?.name || '' }),
        confirmLabel: t(`ui.${kind}s.delete`),
        destructive: true,
      });
      if (confirmed) await mutate(`/api/v1/room-${kind}s/${id}`, 'DELETE', {});
    }
    if (a === 'guest-details') openGuest(id);
    if (a === 'clear-room-filters') {
      state.roomState = '';
      state.roomZone = '';
      renderRoomMap();
    }
    if (a === 'arrival-alerts') openAlerts();
    if (a === 'deposit-paid') {
      const stay = state.data.stays.find(item => item.id === id);
      const confirmed = await confirmAction({
        title: t('ui.deposit.confirm_title'),
        message: t('ui.deposit.confirm_message', { amount: money(stay?.deposit_amount_satang || 0), guest: stay?.guest_name || '', room: stay?.room_name || '' }),
        confirmLabel: t('ui.deposit.mark_paid'),
      });
      if (confirmed) await mutate(`/api/v1/stays/${id}/deposit-paid`, 'POST', {}, null, { saved: t('ui.deposit.saved') });
    }
    if (a === 'suggest-status') await mutate(`/api/v1/suggestions/${id}`, 'PUT', { status: b.dataset.status });
    if (a === 'sign-out') {
      const confirmed = await confirmAction({ title: t('ui.signout.title'), message: t('ui.signout.message'), confirmLabel: t('ui.nav.signout'), destructive: true });
      if (confirmed) b.closest('form').submit();
    }
    if (a === 'enable-alert-popups') await turnOnAlertPopups();
    if (a === 'stay-details') {
      b.closest('dialog')?.close();
      showStay(id);
    }
    if (['checkout', 'extend', 'extend-time', 'upload'].includes(a)) openAction(a, id);
    if (a === 'start-now') {
      b.form.elements.start_time.value = nowTime();
      b.form.elements.start_time.dispatchEvent(new Event('input', { bubbles: true }));
    }
    if (a === 'new-short') openBooking(null, id || null, 'short');
    if (a === 'extend-hours') {
      const f = b.form;
      f.elements.hours.value = b.dataset.hours;
      updateExtendPreview(f);
    }
    if (a === 'booking-mode') {
      setBookingMode(b.form, b.dataset.bookingMode);
      updatePrice();
    }
    if (a === 'feedback-link') await openFeedbackLink(id);
    if (a === 'receipt') window.open(`/receipt?stay=${encodeURIComponent(id)}`, '_blank', 'noopener');
    if (a === 'copy-feedback-link') await copyFeedbackLink();

    if (a === 'check-in') {
      const stay = state.data.stays.find(item => item.id === id);
      const confirmed = await confirmAction({
        title: t('ui.confirm.check_in_title'),
        message: t('ui.confirm.check_in_message', { guest: stay?.guest_name || '', room: stay?.room_name || '' }),
        confirmLabel: t('ui.action.check_in'),
      });
      if (confirmed) await mutate(`/api/v1/stays/${id}/check-in`, 'POST', {});
    }
    if (a === 'delete-booking') {
      const stay = state.data.stays.find(item => item.id === id);
      const confirmed = await confirmAction({
        title: t('ui.confirm.delete_booking_title'),
        message: t('ui.confirm.delete_booking_message', { guest: stay?.guest_name || '', room: stay?.room_name || '' }),
        confirmLabel: t('ui.booking.delete'),
        destructive: true,
      });
      if (confirmed) await mutate(`/api/v1/stays/${id}`, 'DELETE', {});
    }
    if (a === 'delete-room') {
      const room = state.data.rooms.find(item => item.id === id);
      const confirmed = await confirmAction({
        title: t('ui.confirm.delete_room_title'),
        message: t('ui.confirm.delete_room_message', { room: room?.name || '' }),
        confirmLabel: t('ui.rooms.delete'),
        destructive: true,
      });
      if (confirmed) await mutate(`/api/v1/rooms/${id}`, 'DELETE', {});
    }
    if (a === 'print') window.print();

    if (b.dataset.view) {
      state.bookingView = b.dataset.view;
      $$('[data-view]').forEach(btn => btn.setAttribute('aria-pressed', String(btn.dataset.view === state.bookingView)));
      $('#booking-list').hidden = state.bookingView !== 'list';
      $('#booking-calendar').hidden = state.bookingView !== 'calendar';
      if (state.bookingView === 'calendar') scrollCalendar();
      $('[data-columns="bookings"]').hidden = state.bookingView !== 'list';
    }
    if (b.dataset.calendarNav) {
      state.calendar = new Date(state.calendar.getFullYear(), state.calendar.getMonth() + Number(b.dataset.calendarNav), 1);
      renderCalendar();
    }
    if (b.hasAttribute('data-calendar-today')) {
      state.calendar = new Date();
      state.selectedDay = state.data.today;
      state.calendarShown = null;
      renderCalendar();
    }
    if (b.dataset.calendarDay) {
      state.selectedDay = b.dataset.calendarDay;
      renderCalendar();
      $(`[data-calendar-day="${state.selectedDay}"]`)?.focus();
    }
  });

  // Unsaved-changes guard on the form dialogs (Esc goes through the same check).
  $$('form[data-guard]').forEach(form => form.addEventListener('input', () => { form.dataset.dirty = 'true'; }));
  // A file input fires its own bubbling `cancel` when its picker is dismissed (ID card photo, attachments); only the
  // dialog's own cancel (Esc) closes it.
  $$('dialog').forEach(dialog => dialog.addEventListener('cancel', event => {
    if (event.target !== dialog || dialog.id === 'confirm-dialog') return;
    event.preventDefault();
    requestClose(dialog);
  }));
  $('#file-dialog').addEventListener('keydown', e => {
    if (e.key === 'ArrowLeft') showFile(state.fileIndex - 1);
    if (e.key === 'ArrowRight') showFile(state.fileIndex + 1);
  });

  $('#booking-form').addEventListener('input', e => {
    updatePrice();
    if (e.target.name === 'phone') {
      const digits = e.target.value.replace(/\D/g, '');
      const guest = digits.length >= 9 ? state.data.guests.find(g => g.normalized_phone === digits) : null;
      const hint = $('#booking-phone-hint');
      if (guest) {
        e.currentTarget.elements.guest_name.value = guest.name;
        hint.textContent = t(guest.is_regular ? 'ui.booking.found_regular' : 'ui.booking.found', { name: guest.name });
      } else {
        hint.textContent = t('ui.booking.phone_hint');
      }
    }
  });

  $('#booking-form').addEventListener('submit', async e => {
    e.preventDefault();
    const d = formObject(e.currentTarget);
    const id = d.id;
    d.status = d.check_in_now ? 1 : (id ? state.data.stays.find(s => s.id === id).status : 0);
    delete d.id;
    delete d.check_in_now;
    if (d.pet_type === PET_OTHER) d.pet_type = String(d.pet_type_other || '').trim();
    delete d.pet_type_other;
    await mutate(id ? `/api/v1/stays/${id}` : '/api/v1/stays', id ? 'PUT' : 'POST', d, e.currentTarget, { after: saved => saveIdPhoto(saved.id) });
  });

  $('#booking-id-photo').addEventListener('change', e => pickIdPhoto(e.target));
  $('#suggest-form').addEventListener('submit', async e => {
    e.preventDefault();
    const form = e.currentTarget;
    if (await mutate('/api/v1/suggestions', 'POST', formObject(form), form, { saved: t('ui.suggest.sent') })) form.reset();
  });
  $('#booking-id-photo-gallery').addEventListener('change', e => pickIdPhoto(e.target));
  $('#booking-pet-type').addEventListener('change', e => {
    const f = e.target.form;
    syncPetOther(f, true);
    // Choosing a pet with the count still at 0 means one pet.
    if (e.target.value && Number(f.elements.pet_count.value || 0) === 0) f.elements.pet_count.value = 1;
    updatePrice();
  });

  $('#room-type').addEventListener('change', e => applyTypeDefaults(e.target.form));
  $('#user-role').addEventListener('change', e => showRoleHint(e.target.form));

  $('#user-form').addEventListener('submit', async e => {
    e.preventDefault();
    const d = formObject(e.currentTarget);
    const id = d.id;
    delete d.id;
    if (e.currentTarget.elements.role.disabled) d.role = state.users.find(x => x.id === id)?.role;
    if (id) d.active = state.users.find(x => x.id === id)?.active;
    await mutate(id ? `/api/v1/users/${id}` : '/api/v1/users', id ? 'PUT' : 'POST', d, e.currentTarget);
  });

  $('#reset-password-form').addEventListener('submit', async e => {
    e.preventDefault();
    const d = formObject(e.currentTarget);
    await mutate(`/api/v1/users/${d.id}/password`, 'POST', { password: d.password, confirm_password: d.confirm_password }, e.currentTarget);
  });

  // Test installations only (Maintenance__AllowWipe): the form exists only when the switch is on.
  $('#wipe-form')?.addEventListener('submit', async e => {
    e.preventDefault();
    await mutate('/api/v1/maintenance/wipe-bookings', 'POST', formObject(e.currentTarget), e.currentTarget, { saved: t('ui.wipe.done') });
  });

  $('#account-password-form').addEventListener('submit', async e => {
    e.preventDefault();
    const d = formObject(e.currentTarget);
    delete d.id;
    await mutate('/api/v1/account/password', 'POST', d, e.currentTarget);
  });

  for (const kind of ['zone', 'type']) {
    $(`#${kind}-form`).addEventListener('submit', async e => {
      e.preventDefault();
      const d = formObject(e.currentTarget);
      const id = d.id;
      delete d.id;
      await mutate(id ? `/api/v1/room-${kind}s/${id}` : `/api/v1/room-${kind}s`, id ? 'PUT' : 'POST', d, e.currentTarget);
    });
  }

  $('#room-form').addEventListener('submit', async e => {
    e.preventDefault();
    const d = formObject(e.currentTarget);
    const id = d.id;
    delete d.id;
    await mutate(id ? `/api/v1/rooms/${id}` : '/api/v1/rooms', id ? 'PUT' : 'POST', d, e.currentTarget);
  });

  $('#guest-form').addEventListener('submit', async e => {
    e.preventDefault();
    const d = formObject(e.currentTarget);
    const id = d.id;
    delete d.id;
    await mutate(`/api/v1/guests/${id}`, 'PUT', d, e.currentTarget);
  });

  $('#action-form').addEventListener('input', e => {
    if (e.currentTarget.elements.action.value === 'extend-time') updateExtendPreview(e.currentTarget);
  });
  $('#action-form').addEventListener('change', e => {
    if (e.target.name !== 'file') return;
    const file = e.target.files?.[0];
    $('#upload-selected').textContent = file ? `${file.name} · ${fileSize(file.size)}` : '';
  });

  $('#action-form').addEventListener('submit', async e => {
    e.preventDefault();
    const d = formObject(e.currentTarget);
    const id = d.stay_id;
    const action = d.action;
    delete d.stay_id;
    delete d.action;

    if (action === 'extend') {
      const s = state.data.stays.find(x => x.id === id);
      const body = { ...s, deposit_amount: Number(s.deposit_amount_satang) / 100, discount_amount: d.discount_amount, check_out_date: d.check_out_date };
      for (const k of ['id', 'total_amount_satang', 'pet_fee_satang', 'room_name', 'zone', 'room_type', 'room_rate_satang', 'base_guests', 'max_guests', 'extra_guest_fee_satang', 'is_pet_friendly', 'customer_type', 'is_regular', 'feedback_rating', 'created_at', 'updated_at', 'deleted_at', 'guest_id']) {
        delete body[k];
      }
      await mutate(`/api/v1/stays/${id}`, 'PUT', body, e.currentTarget);
      return;
    }
    if (action === 'upload') {
      const progress = $('#upload-progress');
      progress.hidden = false;
      await mutate(`/api/v1/stays/${id}/attachments`, 'POST', new FormData(e.currentTarget), e.currentTarget);
      progress.hidden = true;
      return;
    }
    const done = await mutate(`/api/v1/stays/${id}/${action}`, 'POST', d, e.currentTarget);
    if (done && action === 'checkout') await openFeedbackLink(id);
  });

  $('#stay-search')?.addEventListener('input', () => {
    state.tables.bookings.page = 1;
    renderBookings();
  });
  $('#guest-search')?.addEventListener('input', () => {
    state.tables.guests.page = 1;
    renderGuests();
  });
  $('#regular-only')?.addEventListener('input', renderGuests);
  $('#guest-sort')?.addEventListener('input', e => {
    state.tables.guests.sort = e.target.value;
    state.tables.guests.dir = e.target.value === 'name' ? 'asc' : 'desc';
    renderGuests();
  });

  $('#apply-range')?.addEventListener('click', () => load().catch(e => toast(e.message, 'error')));
  $('#command-search')?.addEventListener('input', renderCommands);
  $('#command-search')?.addEventListener('keydown', e => {
    if (e.key === 'ArrowDown') {
      e.preventDefault();
      $('#command-results button')?.focus();
    }
    if (e.key === 'Enter') {
      e.preventDefault();
      $('#command-results button')?.click();
    }
  });
  $('#command-results')?.addEventListener('keydown', e => {
    const options = $$('#command-results button');
    const index = options.indexOf(document.activeElement);
    const moves = { ArrowDown: (index + 1) % options.length, Home: 0, End: options.length - 1 };
    if (e.key in moves) {
      e.preventDefault();
      options[moves[e.key]]?.focus();
    }
    if (e.key === 'ArrowUp') {
      e.preventDefault();
      if (index <= 0) $('#command-search').focus();
      else options[index - 1]?.focus();
    }
  });
  window.addEventListener('keydown', e => {
    if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
      e.preventDefault();
      openCommand();
    }
  });
  window.addEventListener('hashchange', () => navigate(location.hash.slice(1) || 'today', false));

  $$('[data-range]').forEach(rangeButton => {
    rangeButton.addEventListener('click', () => {
      $$('[data-range]').forEach(option => option.setAttribute('aria-pressed', String(option === rangeButton)));
      const now = new Date();
      const start = new Date(now);
      if (rangeButton.dataset.range === '7days') start.setDate(now.getDate() - 6);
      if (rangeButton.dataset.range === 'month') start.setDate(1);
      $('#range-start').value = iso(start);
      $('#range-end').value = iso(now);
      load().catch(e => toast(e.message, 'error'));
    });
  });

  const now = new Date();
  $('#range-start').value = iso(new Date(now.getFullYear(), now.getMonth(), 1));
  $('#range-end').value = iso(new Date(now.getFullYear(), now.getMonth() + 1, 0));

  $$('[data-manager-only]').forEach(element => { element.hidden = !canManageRooms; });
  $$('[data-booking-control]').forEach(element => { element.hidden = !canBook; });
  // Keeps the bell current (other staff's bookings, a new day) while the dashboard stays open; skipped while someone is
  // in a dialog or a field, so a refresh never disturbs work in progress.
  window.setInterval(() => {
    if (!state.data || $('dialog[open]') || document.activeElement?.matches('input, select, textarea')) return;
    load(false).catch(() => {});
  }, 10 * 60 * 1000);
  document.documentElement.classList.add('app-ready');
  navigate(location.hash.slice(1) || 'today', false);

  load().catch(showLoadFailure);
}

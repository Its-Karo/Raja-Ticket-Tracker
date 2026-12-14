import { createStationCombobox } from './station-combobox.js';
import { createJalaliPicker } from './jalali-picker.js';

const SVG_BELL_OFF = `<svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9"/><path d="M10.3 21a1.94 1.94 0 0 0 3.4 0"/></svg>`;
const SVG_BELL_ON = `<svg width="18" height="18" viewBox="0 0 24 24" fill="currentColor" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9"/><path d="M10.3 21a1.94 1.94 0 0 0 3.4 0"/></svg>`;
const SVG_PAUSE = `<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="6" y="4" width="4" height="16"/><rect x="14" y="4" width="4" height="16"/></svg>`;
const SVG_PLAY = `<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polygon points="6 3 20 12 6 21 6 3"/></svg>`;
const SVG_TRASH = `<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polyline points="3 6 5 6 21 6"/><path d="M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6m3 0V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2"/></svg>`;

const RECENT_ROUTES_KEY = 'karorail-recent-routes';

const state = {
  passengers: 1,
  ticketType: 'Family',
  lastSearchResult: null,
  lastSearchQuery: null,
  filterText: '',
  onlyAvailable: false,
  sortBy: 'time',
  trackingItems: [],
  watcherState: null,
  confirmBeforeAlert: false,
  logs: [],
  logFilter: 'ALL'
};

const el = {
  watcherDot: document.getElementById('watcher-dot'),
  watcherSummary: document.getElementById('watcher-summary'),
  silenceBtn: document.getElementById('silence-alarm-btn'),
  pollNowBtn: document.getElementById('poll-now-btn'),
  globalToggleBtn: document.getElementById('global-toggle-btn'),
  globalToggleLabel: document.getElementById('global-toggle-label'),
  openAboutBtn: document.getElementById('open-about-btn'),
  openSettingsBtn: document.getElementById('open-settings-btn'),
  metricActive: document.getElementById('metric-active'),
  metricGroups: document.getElementById('metric-groups'),
  metricLatency: document.getElementById('metric-latency'),
  metricCountdown: document.getElementById('metric-countdown'),
  recentRoutes: document.getElementById('recent-routes'),
  searchForm: document.getElementById('search-form'),
  searchBtn: document.getElementById('search-btn'),
  swapBtn: document.getElementById('swap-stations-btn'),
  paxDec: document.getElementById('pax-dec'),
  paxInc: document.getElementById('pax-inc'),
  paxVal: document.getElementById('pax-val'),
  resultsBanner: document.getElementById('results-banner'),
  resultsMeta: document.getElementById('results-meta'),
  resultsSummary: document.getElementById('results-summary'),
  resultsFilterInput: document.getElementById('results-filter-input'),
  resultsOnlyAvailBtn: document.getElementById('results-only-avail-btn'),
  resultsSortSelect: document.getElementById('results-sort-select'),
  resultsBuyLink: document.getElementById('results-buy-link'),
  trainResults: document.getElementById('train-results'),
  trackingBadge: document.getElementById('tracking-count-badge'),
  trackingList: document.getElementById('tracking-list'),
  globalErrorBanner: document.getElementById('global-error-banner'),
  pauseAllBtn: document.getElementById('pause-all-btn'),
  resumeAllBtn: document.getElementById('resume-all-btn'),
  clearAllBtn: document.getElementById('clear-all-btn'),
  logsCard: document.getElementById('logs-card'),
  logsToggleBtn: document.getElementById('logs-toggle-btn'),
  logsLatestPreview: document.getElementById('logs-latest-preview'),
  logsToggleHint: document.getElementById('logs-toggle-hint'),
  logsCollapse: document.getElementById('logs-collapse'),
  logsFilterBar: document.getElementById('logs-filter-bar'),
  logsBody: document.getElementById('logs-body'),
  settingsDialog: document.getElementById('settings-dialog'),
  settingsForm: document.getElementById('settings-form'),
  settingsCloseX: document.getElementById('settings-close-x'),
  settingsCancelBtn: document.getElementById('settings-cancel-btn'),
  testSoundBtn: document.getElementById('test-sound-btn'),
  testTgBtn: document.getElementById('test-tg-btn'),
  testTgStatus: document.getElementById('test-tg-status'),
  exportSettingsBtn: document.getElementById('export-settings-btn'),
  importSettingsBtn: document.getElementById('import-settings-btn'),
  importSettingsFile: document.getElementById('import-settings-file'),
  aboutDialog: document.getElementById('about-dialog'),
  aboutCloseX: document.getElementById('about-close-x'),
  aboutCloseBtn: document.getElementById('about-close-btn'),
  confirmClearDialog: document.getElementById('confirm-clear-dialog'),
  toast: document.getElementById('toast')
};

let toastTimer = null;
function showToast(msg) {
  el.toast.textContent = msg;
  el.toast.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { el.toast.hidden = true; }, 3200);
}

// Fallback light-dismiss for WebViews lacking native <dialog closedby="any">.
function installDialogLightDismiss(dialog) {
  if ('closedBy' in HTMLDialogElement.prototype) return;
  const outside = (e) => {
    const r = dialog.getBoundingClientRect();
    return e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom;
  };
  let pressedOutside = false;
  dialog.addEventListener('pointerdown', (e) => { pressedOutside = outside(e); });
  dialog.addEventListener('pointerup', (e) => { if (pressedOutside && outside(e)) dialog.close(); });
}

installDialogLightDismiss(el.settingsDialog);
installDialogLightDismiss(el.aboutDialog);
installDialogLightDismiss(el.confirmClearDialog);

const originBox = createStationCombobox({
  inputEl: document.getElementById('origin-input'),
  listEl: document.getElementById('origin-listbox'),
  initialStation: { code: 1, name: 'تهران', englishName: 'TEHRAN' },
  onSelect: () => {}
});

const destBox = createStationCombobox({
  inputEl: document.getElementById('dest-input'),
  listEl: document.getElementById('dest-listbox'),
  initialStation: { code: 255, name: 'شیراز', englishName: 'SHIRAZ' },
  onSelect: () => {}
});

el.swapBtn.addEventListener('click', () => {
  const from = originBox.getSelected();
  const to = destBox.getSelected();
  originBox.setSelected(to);
  destBox.setSelected(from);
});

function saveRecentRoute(from, to) {
  try {
    const list = JSON.parse(localStorage.getItem(RECENT_ROUTES_KEY) || '[]');
    const filtered = list.filter((r) => !(r.from.code === from.code && r.to.code === to.code));
    filtered.unshift({ from, to });
    localStorage.setItem(RECENT_ROUTES_KEY, JSON.stringify(filtered.slice(0, 3)));
    renderRecentRoutes();
  } catch {}
}

function renderRecentRoutes() {
  try {
    const list = JSON.parse(localStorage.getItem(RECENT_ROUTES_KEY) || '[]');
    el.recentRoutes.replaceChildren();
    list.forEach((r) => {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'chip chip-sm';
      btn.textContent = `${r.from.name} ← ${r.to.name}`;
      btn.addEventListener('click', () => {
        originBox.setSelected(r.from);
        destBox.setSelected(r.to);
        runSearch();
      });
      el.recentRoutes.appendChild(btn);
    });
  } catch {}
}

const datePicker = createJalaliPicker({
  triggerBtn: document.getElementById('date-trigger-btn'),
  dateLabelEl: document.getElementById('selected-date-label'),
  popupEl: document.getElementById('jalali-popup'),
  monthTitleEl: document.getElementById('cal-month-title'),
  gridEl: document.getElementById('cal-grid'),
  prevBtn: document.getElementById('cal-prev-btn'),
  nextBtn: document.getElementById('cal-next-btn'),
  quickContainerEl: document.getElementById('quick-dates'),
  onDatePicked: () => runSearch()
});

el.paxDec.addEventListener('click', () => {
  state.passengers = Math.max(1, state.passengers - 1);
  el.paxVal.textContent = String(state.passengers);
});

el.paxInc.addEventListener('click', () => {
  state.passengers = Math.min(6, state.passengers + 1);
  el.paxVal.textContent = String(state.passengers);
});

document.querySelectorAll('[data-ticket-type]').forEach((btn) => {
  btn.addEventListener('click', () => {
    state.ticketType = btn.dataset.ticketType;
    document.querySelectorAll('[data-ticket-type]').forEach((b) => {
      b.setAttribute('aria-pressed', b === btn ? 'true' : 'false');
    });
  });
});

el.resultsFilterInput.addEventListener('input', (e) => {
  state.filterText = e.target.value.trim().toLowerCase();
  renderSearchResults();
});

el.resultsOnlyAvailBtn.addEventListener('click', () => {
  state.onlyAvailable = !state.onlyAvailable;
  el.resultsOnlyAvailBtn.setAttribute('aria-pressed', state.onlyAvailable ? 'true' : 'false');
  renderSearchResults();
});

el.resultsSortSelect.addEventListener('change', (e) => {
  state.sortBy = e.target.value;
  renderSearchResults();
});

el.searchForm.addEventListener('submit', (e) => {
  e.preventDefault();
  runSearch();
});

async function runSearch() {
  const from = originBox.getSelected();
  const to = destBox.getSelected();
  const goDate = datePicker.getSelectedGoDate();
  if (!from || !to || !goDate) {
    showToast('لطفاً مبدا، مقصد و تاریخ را انتخاب کنید.');
    return;
  }

  saveRecentRoute(from, to);

  const query = {
    fromCode: from.code,
    toCode: to.code,
    goDate,
    passengers: state.passengers,
    ticketType: state.ticketType
  };
  state.lastSearchQuery = { ...query, fromName: from.name, toName: to.name };

  el.searchBtn.disabled = true;
  el.resultsBanner.hidden = true;
  el.trainResults.innerHTML = '<div class="empty-box"><strong>در حال دریافت لیست قطارها از رجا...</strong></div>';

  try {
    const res = await fetch('/api/search', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(query)
    });
    const data = await res.json();
    if (!res.ok) {
      showSearchError(data.error || 'خطا در جستجوی قطارها');
      return;
    }
    state.lastSearchResult = data;
    renderSearchResults();
  } catch (err) {
    showSearchError('ارتباط با سرور محلی برقرار نشد: ' + err.message);
  } finally {
    el.searchBtn.disabled = false;
  }
}

function showSearchError(msg) {
  el.resultsMeta.hidden = true;
  el.resultsBanner.textContent = msg;
  el.resultsBanner.hidden = false;
  el.trainResults.innerHTML = '<div class="empty-box"><strong>امکان دریافت لیست قطارها وجود نداشت</strong><p>لطفاً خطای بالا را بررسی کنید.</p></div>';
}

function findTrackedMatch(trainKey) {
  if (!state.lastSearchQuery) return null;
  const q = state.lastSearchQuery;
  return state.trackingItems.find((t) =>
    t.fromCode === q.fromCode &&
    t.toCode === q.toCode &&
    t.goDate === q.goDate &&
    t.passengers === q.passengers &&
    t.ticketType === q.ticketType &&
    t.trainKey === trainKey
  ) || null;
}

function parseCostNum(costDisplay) {
  if (!costDisplay) return Number.MAX_SAFE_INTEGER;
  const digits = costDisplay.replace(/[^\d]/g, '');
  return digits ? Number(digits) : Number.MAX_SAFE_INTEGER;
}

function renderSearchResults() {
  const data = state.lastSearchResult;
  const q = state.lastSearchQuery;
  if (!data || !q) return;

  if (data.kind !== 'Ok' && data.kind !== 'Empty') {
    showSearchError(data.errorMessage || 'خطا در دریافت اطلاعات از رجا');
    return;
  }

  el.resultsBanner.hidden = true;
  el.resultsMeta.hidden = false;
  const displayDate = `${q.goDate.slice(0, 4)}/${q.goDate.slice(4, 6)}/${q.goDate.slice(6, 8)}`;
  const latencyText = data.latencyMs > 0 ? ` • ${data.latencyMs}ms` : '';
  el.resultsSummary.textContent = `${q.fromName} ← ${q.toName} • ${displayDate} • ${data.trains.length} قطار${latencyText}`;
  el.resultsBuyLink.href = data.buyUrl;

  let list = [...data.trains];
  if (state.onlyAvailable) {
    list = list.filter((t) => t.counting > 0);
  }
  if (state.filterText) {
    list = list.filter((t) =>
      `${t.trainNumber} ${t.wagonName} ${t.wagonInfo} ${t.companyName}`.toLowerCase().includes(state.filterText)
    );
  }
  if (state.sortBy === 'seats') {
    list.sort((a, b) => b.counting - a.counting || a.exitTime.localeCompare(b.exitTime));
  } else if (state.sortBy === 'price') {
    list.sort((a, b) => parseCostNum(a.costDisplay) - parseCostNum(b.costDisplay));
  } else {
    list.sort((a, b) => a.exitTime.localeCompare(b.exitTime));
  }

  if (list.length === 0) {
    el.trainResults.innerHTML = '<div class="empty-box"><strong>قطاری با این فیلتر یافت نشد</strong><p>فیلتر را تغییر دهید یا تاریخ دیگری را بررسی کنید.</p></div>';
    return;
  }

  const frag = document.createDocumentFragment();
  list.forEach((train) => {
    const trackedItem = findTrackedMatch(train.trainKey);
    const isTracked = Boolean(trackedItem);

    const row = document.createElement('div');
    row.className = 'train-row';
    if (isTracked) row.classList.add('is-tracked');
    if (train.counting > 0) row.classList.add('has-seats');

    const info = document.createElement('div');
    const top = document.createElement('div');
    top.className = 'train-top';

    const times = document.createElement('span');
    times.className = 'train-times tabular';
    times.textContent = train.arrivalTime ? `${train.exitTime} → ${train.arrivalTime}` : train.exitTime;

    const numPill = document.createElement('span');
    numPill.className = 'train-number-pill';
    numPill.textContent = `قطار ${train.trainNumber}`;

    top.append(times, numPill);

    const sub = document.createElement('div');
    sub.className = 'train-sub';
    const wagonParts = [train.wagonName, train.wagonInfo, train.companyName].filter(Boolean).join(' • ');
    const priceText = train.costDisplay ? `${train.costDisplay} ریال` : '';
    sub.textContent = priceText ? `${wagonParts} — ${priceText}` : wagonParts;

    info.append(top, sub);

    const actions = document.createElement('div');
    actions.className = 'train-actions';

    const seatPill = document.createElement('span');
    seatPill.className = 'seat-pill ' + (train.counting > 0 ? 'available' : 'zero');
    seatPill.textContent = train.counting > 0 ? `${train.counting} صندلی` : 'تکمیل (۰)';

    const bellBtn = document.createElement('button');
    bellBtn.type = 'button';
    bellBtn.className = 'bell-btn' + (isTracked ? ' active' : '');
    bellBtn.setAttribute('aria-pressed', isTracked ? 'true' : 'false');
    bellBtn.setAttribute('aria-label', isTracked ? 'حذف از لیست یادآوری' : 'افزودن به لیست یادآوری');
    bellBtn.title = isTracked ? 'در لیست یادآوری فعال است (کلیک برای حذف)' : 'زنگوله: افزودن به لیست یادآوری';
    bellBtn.innerHTML = isTracked ? SVG_BELL_ON : SVG_BELL_OFF;
    bellBtn.addEventListener('click', () => toggleTrainTracking(train, trackedItem));

    actions.append(seatPill, bellBtn);
    row.append(info, actions);
    frag.appendChild(row);
  });

  el.trainResults.replaceChildren(frag);
}

async function toggleTrainTracking(train, existingTracked) {
  if (existingTracked) {
    const res = await fetch(`/api/tracking/${existingTracked.id}`, { method: 'DELETE' });
    if (res.ok) {
      showToast(`قطار ${train.trainNumber} از لیست یادآوری حذف شد.`);
      await refreshTracking();
    }
    return;
  }

  const q = state.lastSearchQuery;
  const res = await fetch('/api/tracking', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({
      fromCode: q.fromCode,
      fromName: q.fromName,
      toCode: q.toCode,
      toName: q.toName,
      goDate: q.goDate,
      passengers: q.passengers,
      ticketType: q.ticketType,
      train
    })
  });
  if (res.ok) {
    showToast(`قطار ${train.trainNumber} به لیست یادآوری اضافه شد.`);
    await refreshTracking();
  }
}

function renderTrackingList() {
  const items = state.trackingItems;
  el.trackingBadge.textContent = String(items.length);

  const hasItems = items.length > 0;
  const hasActive = items.some((i) => !i.isPaused && i.status !== 'Expired');
  const hasPaused = items.some((i) => i.isPaused && i.status !== 'Expired');
  el.pauseAllBtn.hidden = !hasActive;
  el.resumeAllBtn.hidden = !hasPaused;
  el.clearAllBtn.hidden = !hasItems;

  if (!hasItems) {
    el.trackingList.innerHTML = `
      <div class="empty-box">
        <strong>هنوز قطاری برای رهگیری انتخاب نشده</strong>
        <p>از ستون جستجو، زنگوله کنار هر قطار را بزنید تا به‌صورت خودکار در پس‌زمینه پایش شود.</p>
      </div>`;
    renderSearchResults();
    return;
  }

  const frag = document.createDocumentFragment();
  items.forEach((item) => {
    const card = document.createElement('div');
    card.className = `track-card status-${item.status}`;

    const head = document.createElement('div');
    head.className = 'track-card-head';

    const titleWrap = document.createElement('div');
    const route = document.createElement('div');
    route.className = 'track-route';
    const d = item.goDate;
    const dateFmt = `${d.slice(0, 4)}/${d.slice(4, 6)}/${d.slice(6, 8)}`;
    route.textContent = `قطار ${item.trainNumber} — ${item.fromName} ← ${item.toName}`;

    const sub = document.createElement('div');
    sub.className = 'track-sub';
    sub.textContent = `${dateFmt} • ساعت ${item.exitTime} • ${item.wagonName}`;

    const telemetry = document.createElement('div');
    telemetry.className = 'track-telemetry tabular';
    const checkPart = item.checkCount > 0 ? `${item.checkCount} بررسی` : 'بدون بررسی';
    const latPart = item.lastLatencyMs > 0 ? ` • ${item.lastLatencyMs}ms` : '';
    telemetry.textContent = `${checkPart}${latPart}`;

    const delta = item.lastCounting - item.previousCounting;
    if (delta > 0 && item.checkCount > 1) {
      const deltaBadge = document.createElement('span');
      deltaBadge.className = 'delta-badge';
      deltaBadge.textContent = `+${delta}`;
      telemetry.appendChild(deltaBadge);
    }

    titleWrap.append(route, sub, telemetry);

    const statusTag = document.createElement('span');
    statusTag.className = `track-status-tag ${item.status}`;
    statusTag.textContent = formatItemStatus(item);

    head.append(titleWrap, statusTag);

    if (item.lastError && item.status === 'Error') {
      const errNote = document.createElement('div');
      errNote.className = 'track-sub';
      errNote.style.color = 'var(--status-warning)';
      errNote.textContent = item.lastError;
      card.append(head, errNote);
    } else {
      card.append(head);
    }

    const foot = document.createElement('div');
    foot.className = 'track-card-foot';

    const minSeatsWrap = document.createElement('div');
    minSeatsWrap.className = 'min-seats-control';
    const minLbl = document.createElement('span');
    minLbl.textContent = 'حداقل صندلی:';
    const stepper = document.createElement('div');
    stepper.className = 'mini-stepper';
    const dec = document.createElement('button');
    dec.type = 'button';
    dec.textContent = '−';
    dec.ariaLabel = 'کاهش حداقل صندلی';
    dec.addEventListener('click', () => updateMinSeats(item.id, Math.max(1, item.minSeats - 1)));
    const val = document.createElement('span');
    val.textContent = String(item.minSeats);
    const inc = document.createElement('button');
    inc.type = 'button';
    inc.textContent = '+';
    inc.ariaLabel = 'افزایش حداقل صندلی';
    inc.addEventListener('click', () => updateMinSeats(item.id, Math.min(20, item.minSeats + 1)));
    stepper.append(dec, val, inc);
    minSeatsWrap.append(minLbl, stepper);

    const actions = document.createElement('div');
    actions.className = 'track-card-actions';

    if (item.status !== 'Expired') {
      const pauseBtn = document.createElement('button');
      pauseBtn.type = 'button';
      pauseBtn.className = 'btn btn-sm';
      pauseBtn.innerHTML = item.isPaused ? `${SVG_PLAY}<span>ادامه</span>` : `${SVG_PAUSE}<span>مکث</span>`;
      pauseBtn.addEventListener('click', () => toggleItemPause(item));
      actions.appendChild(pauseBtn);
    }

    const buyLink = document.createElement('a');
    buyLink.className = 'btn btn-sm';
    buyLink.href = `https://www.raja.ir/search?adult=${item.passengers}&child=0&infant=0&movetype=1&ischarter=false&fs=${item.fromCode}&ts=${item.toCode}&godate=${item.goDate}&tickettype=${item.ticketType}&returndate=&numberpassenger=${item.passengers}&mode=Train`;
    buyLink.target = '_blank';
    buyLink.rel = 'noopener noreferrer';
    buyLink.textContent = 'خرید';

    const delBtn = document.createElement('button');
    delBtn.type = 'button';
    delBtn.className = 'btn btn-sm btn-ghost';
    delBtn.ariaLabel = 'حذف از لیست یادآوری';
    delBtn.title = 'حذف';
    delBtn.innerHTML = SVG_TRASH;
    delBtn.addEventListener('click', () => removeTracked(item.id));

    actions.append(buyLink, delBtn);
    foot.append(minSeatsWrap, actions);
    card.appendChild(foot);
    frag.appendChild(card);
  });

  el.trackingList.replaceChildren(frag);
  renderSearchResults();
}

function formatItemStatus(item) {
  if (item.status === 'Expired') return 'منقضی شده';
  if (item.isPaused) return 'متوقف';
  if (item.status === 'Available') return `آزاد شد! (${item.lastCounting} صندلی)`;
  if (item.status === 'Error') return 'خطای ارتباط';
  if (state.confirmBeforeAlert && item.pendingConfirmHits === 1 && item.lastCounting >= item.minSeats) {
    return `تایید اولیه (${item.lastCounting})`;
  }
  if (!item.lastCheckedAt) return 'در صف پایش...';
  const time = new Date(item.lastCheckedAt).toLocaleTimeString('fa-IR', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
  return `صندلی: ${item.lastCounting} (${time})`;
}

async function updateMinSeats(id, minSeats) {
  await fetch(`/api/tracking/${id}`, {
    method: 'PATCH',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ minSeats })
  });
  await refreshTracking();
}

async function toggleItemPause(item) {
  const action = item.isPaused ? 'resume' : 'pause';
  await fetch(`/api/tracking/${item.id}/${action}`, { method: 'PATCH' });
  await refreshTracking();
}

async function removeTracked(id) {
  await fetch(`/api/tracking/${id}`, { method: 'DELETE' });
  await refreshTracking();
}

el.pauseAllBtn.addEventListener('click', async () => {
  await fetch('/api/tracking/pause-all', { method: 'POST' });
  await refreshTracking();
});

el.resumeAllBtn.addEventListener('click', async () => {
  await fetch('/api/tracking/resume-all', { method: 'POST' });
  await refreshTracking();
});

el.clearAllBtn.addEventListener('click', () => {
  el.confirmClearDialog.returnValue = '';
  el.confirmClearDialog.showModal();
});

el.confirmClearDialog.addEventListener('close', async () => {
  const val = el.confirmClearDialog.returnValue;
  el.confirmClearDialog.returnValue = '';
  if (val === 'confirm') {
    await fetch('/api/tracking', { method: 'DELETE' });
    await refreshTracking();
    showToast('لیست یادآوری پاک شد.');
  }
});

function renderWatcherState(s) {
  state.watcherState = s;
  if (!s) return;

  el.silenceBtn.hidden = !s.isAlarmActive;
  el.globalToggleLabel.textContent = s.isGlobalPaused ? 'شروع پایش' : 'مکث پایش';
  el.pollNowBtn.disabled = s.isGlobalPaused || s.isPollingNow || s.activeTrackedCount === 0;

  el.metricActive.textContent = String(s.activeTrackedCount);
  el.metricGroups.textContent = String(s.activeGroupCount);
  el.metricLatency.textContent = s.lastLatencyMs > 0 ? `${s.lastLatencyMs} ms` : '—';
  updateCountdownText();

  el.watcherDot.className = 'status-dot';
  if (s.isAlarmActive) {
    el.watcherDot.classList.add('alarm');
    el.watcherSummary.textContent = 'ظرفیت آزاد شد!';
  } else if (s.isGlobalPaused) {
    el.watcherDot.classList.add('paused');
    el.watcherSummary.textContent = 'پایش سراسری متوقف است';
  } else if (s.activeTrackedCount === 0) {
    el.watcherDot.classList.add('paused');
    el.watcherSummary.textContent = 'آماده — قطاری در صف نیست';
  } else if (s.isPollingNow) {
    el.watcherDot.classList.add('polling');
    el.watcherSummary.textContent = `در حال استعلام (${s.activeTrackedCount} قطار)...`;
  } else if (s.lastError) {
    el.watcherDot.classList.add('error');
    el.watcherSummary.textContent = `فعال با خطا (${s.activeTrackedCount} قطار)`;
  } else {
    el.watcherSummary.textContent = `فعال: ${s.activeTrackedCount} قطار (هر ${s.effectiveCycleSeconds} ثانیه)`;
  }

  if (s.lastError && !s.isGlobalPaused) {
    el.globalErrorBanner.textContent = s.lastError;
    el.globalErrorBanner.hidden = false;
  } else {
    el.globalErrorBanner.hidden = true;
  }
}

function updateCountdownText() {
  const s = state.watcherState;
  if (!s || s.isGlobalPaused || s.activeTrackedCount === 0) {
    el.metricCountdown.textContent = '—';
    return;
  }
  if (s.isPollingNow) {
    el.metricCountdown.textContent = 'در حال بررسی';
    return;
  }
  if (!s.nextCheckAt) {
    el.metricCountdown.textContent = `${s.effectiveCycleSeconds}s`;
    return;
  }
  const sec = Math.max(0, Math.ceil((new Date(s.nextCheckAt).getTime() - Date.now()) / 1000));
  el.metricCountdown.textContent = `${sec}s`;
}

setInterval(updateCountdownText, 1000);

el.silenceBtn.addEventListener('click', async () => {
  await fetch('/api/alerts/silence', { method: 'POST' });
  await refreshState();
});

el.pollNowBtn.addEventListener('click', async () => {
  el.pollNowBtn.disabled = true;
  await fetch('/api/watcher/poll-now', { method: 'POST' });
  await Promise.all([refreshTracking(), refreshState()]);
});

el.globalToggleBtn.addEventListener('click', async () => {
  const paused = state.watcherState?.isGlobalPaused;
  await fetch(paused ? '/api/watcher/resume' : '/api/watcher/pause', { method: 'POST' });
  await refreshState();
});

// Logs Drawer
el.logsToggleBtn.addEventListener('click', () => {
  const opening = !el.logsCard.classList.contains('is-open');
  el.logsCard.classList.toggle('is-open', opening);
  el.logsToggleBtn.setAttribute('aria-expanded', opening ? 'true' : 'false');
  el.logsCollapse.setAttribute('aria-hidden', opening ? 'false' : 'true');
  el.logsToggleHint.textContent = opening ? 'بستن گزارش' : 'مشاهده گزارش';
});

document.querySelectorAll('[data-log-filter]').forEach((btn) => {
  btn.addEventListener('click', () => {
    state.logFilter = btn.dataset.logFilter;
    document.querySelectorAll('[data-log-filter]').forEach((b) => {
      b.classList.toggle('active', b === btn);
    });
    renderLogs();
  });
});

function renderLogs() {
  if (state.logs.length > 0) {
    el.logsLatestPreview.textContent = `آخرین رویداد: ${state.logs[0].message}`;
  }
  const visible = state.logs.filter((entry) => {
    if (state.logFilter === 'ALL') return true;
    if (state.logFilter === 'ALERT') return entry.level === 'ALERT';
    return entry.level === 'WARN' || entry.level === 'ERROR';
  });

  const frag = document.createDocumentFragment();
  if (visible.length === 0) {
    const empty = document.createElement('div');
    empty.className = 'log-empty';
    empty.textContent = 'هنوز رویدادی در این فیلتر ثبت نشده است.';
    frag.appendChild(empty);
  }
  visible.forEach((entry) => {
    const row = document.createElement('div');
    row.className = 'log-line';

    const t = document.createElement('span');
    t.className = 'log-time';
    t.textContent = new Date(entry.timestamp).toLocaleTimeString('fa-IR', { hour: '2-digit', minute: '2-digit', second: '2-digit' });

    const lvl = document.createElement('span');
    lvl.className = `log-level ${entry.level}`;
    lvl.textContent = entry.level;

    const msg = document.createElement('span');
    msg.textContent = entry.message;

    row.append(t, lvl, msg);
    frag.appendChild(row);
  });
  el.logsBody.replaceChildren(frag);
}

// Theme & Settings
function applyTheme(theme) {
  const meta = document.querySelector('meta[name="color-scheme"]');
  try {
    if (theme === 'light' || theme === 'dark') {
      meta.content = theme;
      localStorage.setItem('karorail-theme', theme);
    } else {
      meta.content = 'light dark';
      localStorage.removeItem('karorail-theme');
    }
  } catch {}
}

function populateSettingsForm(s) {
  state.confirmBeforeAlert = Boolean(s.confirmBeforeAlert);
  document.getElementById('set-poll-seconds').value = s.pollSeconds;
  document.getElementById('set-repeat-min').value = s.alertRepeatMinutes;
  document.getElementById('set-confirm-alert').checked = Boolean(s.confirmBeforeAlert);
  document.getElementById('set-sound').checked = s.soundAlertEnabled;
  document.getElementById('set-open-browser').checked = s.openBrowserOnAlert;
  document.getElementById('set-start-min').checked = s.startMinimized;
  document.getElementById('set-autostart').checked = s.autoStartWindows;
  document.getElementById('set-theme').value = s.theme || 'system';
  document.getElementById('set-tg-token').value = s.telegramBotToken || '';
  document.getElementById('set-tg-chat').value = s.telegramChatId || '';
  document.getElementById('set-tg-base').value = s.telegramApiBaseUrl || '';
  document.getElementById('set-raja-proxy').value = s.rajaProxyUrl || '';
  document.getElementById('set-tg-proxy').value = s.telegramProxyUrl || '';
  el.testTgStatus.textContent = '';
}

el.openSettingsBtn.addEventListener('click', async () => {
  const res = await fetch('/api/settings');
  if (res.ok) {
    populateSettingsForm(await res.json());
  }
  el.settingsDialog.showModal();
});

el.settingsCloseX.addEventListener('click', () => el.settingsDialog.close());
el.settingsCancelBtn.addEventListener('click', () => el.settingsDialog.close());

function readSettingsForm() {
  return {
    pollSeconds: Number(document.getElementById('set-poll-seconds').value) || 8,
    alertRepeatMinutes: Number(document.getElementById('set-repeat-min').value) || 10,
    confirmBeforeAlert: document.getElementById('set-confirm-alert').checked,
    soundAlertEnabled: document.getElementById('set-sound').checked,
    openBrowserOnAlert: document.getElementById('set-open-browser').checked,
    startMinimized: document.getElementById('set-start-min').checked,
    autoStartWindows: document.getElementById('set-autostart').checked,
    theme: document.getElementById('set-theme').value,
    telegramBotToken: document.getElementById('set-tg-token').value.trim(),
    telegramChatId: document.getElementById('set-tg-chat').value.trim(),
    telegramApiBaseUrl: document.getElementById('set-tg-base').value.trim(),
    rajaProxyUrl: document.getElementById('set-raja-proxy').value.trim(),
    telegramProxyUrl: document.getElementById('set-tg-proxy').value.trim()
  };
}

el.settingsForm.addEventListener('submit', async (e) => {
  e.preventDefault();
  const payload = readSettingsForm();
  const res = await fetch('/api/settings', {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload)
  });
  const data = await res.json();
  if (!res.ok) {
    showToast(data.error || 'خطا در ذخیره تنظیمات');
    return;
  }
  state.confirmBeforeAlert = Boolean(data.confirmBeforeAlert);
  applyTheme(data.theme);
  el.settingsDialog.close();
  renderTrackingList();
  showToast('تنظیمات ذخیره شد.');
});

el.testSoundBtn.addEventListener('click', async () => {
  const res = await fetch('/api/settings/test-sound', { method: 'POST' });
  const data = await res.json();
  if (!data.ok && data.message) showToast(data.message);
});

el.testTgBtn.addEventListener('click', async () => {
  el.testTgStatus.textContent = 'در حال ارسال...';
  const res = await fetch('/api/settings/test-telegram', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(readSettingsForm())
  });
  const data = await res.json();
  el.testTgStatus.style.color = res.ok ? 'var(--status-success)' : 'var(--status-danger)';
  el.testTgStatus.textContent = res.ok ? 'ارسال شد' : `ناموفق: ${data.error || 'خطای اتصال'}`;
});

el.exportSettingsBtn.addEventListener('click', async () => {
  const res = await fetch('/api/settings/export');
  if (!res.ok) return;
  const blob = new Blob([await res.text()], { type: 'application/json' });
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob);
  a.download = 'karorail-settings.json';
  a.click();
  URL.revokeObjectURL(a.href);
});

el.importSettingsBtn.addEventListener('click', () => el.importSettingsFile.click());

el.importSettingsFile.addEventListener('change', async (e) => {
  const file = e.target.files?.[0];
  e.target.value = '';
  if (!file) return;
  const json = await file.text();
  const res = await fetch('/api/settings/import', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ json })
  });
  const data = await res.json();
  if (!res.ok) {
    showToast(data.error || 'فایل تنظیمات معتبر نیست.');
    return;
  }
  populateSettingsForm(data);
  applyTheme(data.theme);
  showToast('تنظیمات با موفقیت وارد و اعمال شد.');
});

// About Dialog
el.openAboutBtn.addEventListener('click', async () => {
  try {
    const res = await fetch('/api/about');
    if (res.ok) {
      const info = await res.json();
      document.getElementById('about-version').textContent = info.version;
      document.getElementById('about-dev').textContent = info.developer;
      document.getElementById('about-runtime').textContent = `${info.runtime} (${info.os})`;
      const link = document.getElementById('about-repo-link');
      link.href = info.repoUrl;
    }
  } catch {}
  el.aboutDialog.showModal();
});

el.aboutCloseX.addEventListener('click', () => el.aboutDialog.close());
el.aboutCloseBtn.addEventListener('click', () => el.aboutDialog.close());

async function refreshTracking() {
  const res = await fetch('/api/tracking');
  if (res.ok) {
    state.trackingItems = await res.json();
    renderTrackingList();
  }
}

async function refreshState() {
  const res = await fetch('/api/state');
  if (res.ok) {
    renderWatcherState(await res.json());
  }
}

async function refreshLogs() {
  const res = await fetch('/api/logs?limit=100');
  if (res.ok) {
    state.logs = await res.json();
    renderLogs();
  }
}

function connectSignalR() {
  if (!window.signalR) return;
  const conn = new signalR.HubConnectionBuilder()
    .withUrl('/hubs/watcher')
    .withAutomaticReconnect()
    .build();

  conn.on('TrackingListUpdated', (items) => {
    state.trackingItems = items || [];
    renderTrackingList();
  });

  conn.on('WatcherStateChanged', (status) => {
    renderWatcherState(status);
  });

  conn.on('LogAdded', (entry) => {
    state.logs.unshift(entry);
    if (state.logs.length > 200) state.logs.pop();
    renderLogs();
  });

  conn.start().catch(() => {});
}

// Bootstrap
renderRecentRoutes();
await Promise.all([
  datePicker.init(),
  refreshTracking(),
  refreshState(),
  refreshLogs()
]);
const settingsRes = await fetch('/api/settings');
if (settingsRes.ok) {
  const s = await settingsRes.json();
  state.confirmBeforeAlert = Boolean(s.confirmBeforeAlert);
  applyTheme(s.theme);
}
connectSignalR();

export function createJalaliPicker({
  triggerBtn,
  dateLabelEl,
  popupEl,
  monthTitleEl,
  gridEl,
  prevBtn,
  nextBtn,
  quickContainerEl,
  onDatePicked
}) {
  let selectedGoDate = '';
  let viewYear = 1405;
  let viewMonth = 1;
  let quickDates = [];

  async function init() {
    const [quickRes, monthRes] = await Promise.all([
      fetch('/api/calendar/quick'),
      fetch('/api/calendar/month')
    ]);
    quickDates = quickRes.ok ? await quickRes.json() : [];
    const monthView = monthRes.ok ? await monthRes.json() : null;
    if (monthView) {
      viewYear = monthView.year;
      viewMonth = monthView.month;
      renderMonth(monthView);
    }
    if (quickDates.length > 0 && !selectedGoDate) {
      selectDate(quickDates[0].goDate, quickDates[0].displayDate, { triggerSearch: false });
    }
    renderQuickChips();
  }

  function renderQuickChips() {
    quickContainerEl.replaceChildren();
    quickDates.forEach((qd) => {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'chip' + (qd.goDate === selectedGoDate ? ' active' : '');
      btn.textContent = qd.label;
      btn.title = `${qd.weekdayName} ${qd.displayDate}`;
      btn.addEventListener('click', () => {
        selectDate(qd.goDate, qd.displayDate, { triggerSearch: true });
        closePopup();
      });
      quickContainerEl.appendChild(btn);
    });
  }

  async function loadMonth(year, month) {
    const res = await fetch(`/api/calendar/month?year=${year}&month=${month}`);
    if (!res.ok) return;
    const view = await res.json();
    viewYear = view.year;
    viewMonth = view.month;
    renderMonth(view);
  }

  function renderMonth(view) {
    monthTitleEl.textContent = `${view.monthName} ${view.year}`;
    gridEl.replaceChildren();

    for (let i = 0; i < view.leadingEmptyDays; i++) {
      const empty = document.createElement('span');
      gridEl.appendChild(empty);
    }

    view.cells.forEach((cell) => {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = 'cal-day';
      if (cell.isToday) btn.classList.add('today');
      if (cell.isHoliday) btn.classList.add('friday');
      if (cell.goDate === selectedGoDate) btn.classList.add('selected');
      btn.disabled = cell.isPast;
      btn.textContent = String(cell.day);
      btn.title = cell.displayDate;
      btn.addEventListener('click', () => {
        selectDate(cell.goDate, cell.displayDate, { triggerSearch: true });
        closePopup();
      });
      gridEl.appendChild(btn);
    });
  }

  function selectDate(goDate, displayDate, { triggerSearch }) {
    selectedGoDate = goDate;
    dateLabelEl.textContent = displayDate;
    renderQuickChips();
    loadMonth(Number(goDate.slice(0, 4)), Number(goDate.slice(4, 6)));
    if (triggerSearch) {
      onDatePicked?.(goDate, displayDate);
    }
  }

  function openPopup() {
    popupEl.hidden = false;
    triggerBtn.setAttribute('aria-expanded', 'true');
  }

  function closePopup() {
    popupEl.hidden = true;
    triggerBtn.setAttribute('aria-expanded', 'false');
  }

  triggerBtn.addEventListener('click', () => {
    if (popupEl.hidden) openPopup();
    else closePopup();
  });

  prevBtn.addEventListener('click', () => {
    let m = viewMonth - 1;
    let y = viewYear;
    if (m < 1) { m = 12; y -= 1; }
    loadMonth(y, m);
  });

  nextBtn.addEventListener('click', () => {
    let m = viewMonth + 1;
    let y = viewYear;
    if (m > 12) { m = 1; y += 1; }
    loadMonth(y, m);
  });

  document.addEventListener('pointerdown', (e) => {
    if (!popupEl.hidden && !popupEl.contains(e.target) && !triggerBtn.contains(e.target)) {
      closePopup();
    }
  });

  return {
    init,
    getSelectedGoDate: () => selectedGoDate
  };
}

export function createStationCombobox({ inputEl, listEl, initialStation, onSelect }) {
  let selected = initialStation || null;
  let options = [];
  let activeIdx = -1;
  let debounceTimer = null;

  if (selected) {
    inputEl.value = selected.name;
  }

  async function fetchStations(query) {
    const res = await fetch(`/api/stations?q=${encodeURIComponent(query || '')}&limit=30`);
    if (!res.ok) return;
    options = await res.json();
    activeIdx = options.length > 0 ? 0 : -1;
    renderList();
  }

  function renderList() {
    listEl.replaceChildren();
    if (options.length === 0) {
      const empty = document.createElement('li');
      empty.className = 'combobox-option';
      empty.textContent = 'ایستگاهی با این نام پیدا نشد';
      listEl.appendChild(empty);
      openList();
      return;
    }

    options.forEach((st, idx) => {
      const li = document.createElement('li');
      li.className = 'combobox-option';
      li.setAttribute('role', 'option');
      li.setAttribute('aria-selected', idx === activeIdx ? 'true' : 'false');

      const main = document.createElement('div');
      main.className = 'station-main';

      const nameEl = document.createElement('span');
      nameEl.className = 'station-name';
      nameEl.textContent = st.name;

      const enEl = document.createElement('span');
      enEl.className = 'station-en tabular';
      enEl.textContent = `${st.englishName || ''} (${st.code})`;

      main.append(nameEl, enEl);
      li.appendChild(main);

      if (st.group) {
        const tag = document.createElement('span');
        tag.className = 'station-tag';
        tag.textContent = 'پرتردد';
        li.appendChild(tag);
      }

      li.addEventListener('mousedown', (e) => {
        e.preventDefault();
        choose(st);
      });

      listEl.appendChild(li);
    });
    openList();
  }

  function openList() {
    listEl.hidden = false;
    inputEl.setAttribute('aria-expanded', 'true');
  }

  function closeList() {
    listEl.hidden = true;
    inputEl.setAttribute('aria-expanded', 'false');
  }

  function choose(st) {
    selected = st;
    inputEl.value = st.name;
    closeList();
    onSelect?.(st);
  }

  inputEl.addEventListener('focus', () => {
    inputEl.select();
    fetchStations('');
  });

  inputEl.addEventListener('input', () => {
    clearTimeout(debounceTimer);
    debounceTimer = setTimeout(() => fetchStations(inputEl.value), 120);
  });

  inputEl.addEventListener('keydown', (e) => {
    if (listEl.hidden && (e.key === 'ArrowDown' || e.key === 'ArrowUp')) {
      fetchStations(inputEl.value);
      return;
    }
    if (listEl.hidden) return;

    if (e.key === 'ArrowDown') {
      e.preventDefault();
      activeIdx = Math.min(options.length - 1, activeIdx + 1);
      renderList();
      listEl.children[activeIdx]?.scrollIntoView({ block: 'nearest' });
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      activeIdx = Math.max(0, activeIdx - 1);
      renderList();
      listEl.children[activeIdx]?.scrollIntoView({ block: 'nearest' });
    } else if (e.key === 'Enter') {
      if (activeIdx >= 0 && options[activeIdx]) {
        e.preventDefault();
        choose(options[activeIdx]);
      }
    } else if (e.key === 'Escape') {
      closeList();
    }
  });

  inputEl.addEventListener('blur', () => {
    setTimeout(() => {
      closeList();
      if (selected && inputEl.value.trim() !== selected.name) {
        inputEl.value = selected.name;
      }
    }, 120);
  });

  return {
    getSelected: () => selected,
    setSelected: (st) => {
      selected = st;
      inputEl.value = st ? st.name : '';
    }
  };
}

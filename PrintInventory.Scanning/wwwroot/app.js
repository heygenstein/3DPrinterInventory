'use strict';

const $ = id => document.getElementById(id);
const views = ['pairView', 'listView', 'scanView'];
const MAX_PHOTO_BYTES = 30 * 1024 * 1024;  // same limits as the server
const MAX_MODEL_BYTES = 100 * 1024 * 1024;
const STATE_TEXT = {
  Photos: 'Fotoğraf topluyor', Processing: 'İşleniyor', Ready: 'Model hazır',
  Sent: 'Envanterde', Failed: 'Hata'
};

let currentScan = null;
let engine = { ready: false, message: '' };
let busy = false;
let pollTimer = null;

function show(view) {
  views.forEach(v => { $(v).hidden = v !== view; });
  $('back').hidden = view !== 'scanView';
  if (view !== 'scanView') stopPolling();
}

function message(text, isError = false) {
  $('message').textContent = text;
  $('message').className = isError ? 'error' : '';
  $('message').hidden = !text;
}

async function api(path, options = {}) {
  const headers = { 'X-MeshCep': '1', ...(options.headers || {}) };
  if (options.json !== undefined) {
    headers['Content-Type'] = 'application/json';
    options.body = JSON.stringify(options.json);
  }

  let response;
  try {
    response = await fetch(path, { ...options, headers });
  } catch {
    throw new Error('Bilgisayara ulaşılamıyor. Aynı Wi-Fi ağında olduğunuzu ve Baskı Envanteri\'nde telefon bağlantısının açık olduğunu kontrol edin.');
  }

  const data = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) {
    if (response.status === 401 && path !== '/api/pair') show('pairView');
    throw new Error((data && data.error) || `İstek başarısız (${response.status}).`);
  }
  return data;
}

// Runs an action and shows its error to the user.
function run(action) {
  message('');
  action().catch(error => message(error.message, true));
}

function setBusy(value) {
  busy = value;
  ['photos', 'modelFile', 'delete', 'back'].forEach(id => { $(id).disabled = value; });
  $('process').disabled = value || !engine.ready || !currentScan || currentScan.photoCount < 3;
  document.querySelectorAll('#scanView button[type=submit]').forEach(b => { b.disabled = value; });
}

const mm = value => value.toLocaleString('tr-TR', { maximumFractionDigits: 1 });

async function showList() {
  currentScan = null;
  const scans = await api('/api/scans');
  $('scanList').replaceChildren(...scans.map(scan => {
    const button = document.createElement('button');
    button.className = 'row';
    button.textContent = `${scan.name} · ${STATE_TEXT[scan.state] || scan.state} · ${scan.photoCount} fotoğraf`;
    button.addEventListener('click', () => showScan(scan));
    const item = document.createElement('li');
    item.append(button);
    return item;
  }));
  $('emptyList').hidden = scans.length > 0;
  show('listView');
}

function showScan(scan) {
  const changedScan = !currentScan || currentScan.id !== scan.id;
  currentScan = scan;
  $('scanTitle').textContent = scan.name;
  $('scanState').textContent = STATE_TEXT[scan.state] || scan.state;
  $('scanState').className = 'chip ' + scan.state.toLowerCase();
  $('photoCount').textContent = `${scan.photoCount} fotoğraf`;
  if (changedScan) {
    $('uploadStatus').textContent = '';
    $('modelName').value = scan.name;
    message('');
  }

  const processing = scan.state === 'Processing';
  const hasModel = !!scan.model && (scan.state === 'Ready' || scan.state === 'Sent');
  $('photosStep').hidden = processing || hasModel;
  $('uploadModelStep').hidden = processing;
  $('processingStep').hidden = !processing;
  $('modelStep').hidden = !hasModel;
  $('sendStep').hidden = scan.state !== 'Ready';
  $('sentInfo').hidden = scan.state !== 'Sent';
  $('delete').hidden = processing;

  $('process').disabled = busy || !engine.ready || scan.photoCount < 3;
  $('engineMessage').hidden = engine.ready;
  $('engineMessage').textContent = engine.message || '';

  if (scan.state === 'Failed' && scan.error) message(scan.error, true);

  if (hasModel) {
    const m = scan.model;
    $('preview').src = `/api/scans/${scan.id}/preview.png?t=${Date.now()}`;
    $('modelSize').textContent = `${mm(m.widthMm)} × ${mm(m.depthMm)} × ${mm(m.heightMm)} mm`;
    const warnings = [];
    if (!scan.longestSideMm) warnings.push('Ölçü girilmedi: fotoğraflardan gerçek boyut anlaşılamaz. En uzun kenarı ölçüp aşağıya yazın.');
    if (!m.fitsBed) warnings.push('Model yazıcının tablasına sığmıyor.');
    if (!m.watertight) warnings.push('Modelde delikler var; dilimleyici sorun çıkarabilir, gram tahmini daha kaba olur.');
    if (m.removedBodies > 0) warnings.push(`${m.removedBodies} küçük kopuk parça temizlendi.`);
    $('modelWarnings').replaceChildren(...warnings.map(text => {
      const li = document.createElement('li');
      li.textContent = text;
      return li;
    }));
    if (changedScan) $('longestSide').value = scan.longestSideMm || '';
    $('download').href = `/api/scans/${scan.id}/model.stl`;
  }
  if (scan.state === 'Sent') {
    $('sentInfo').textContent = `✓ Envantere eklendi (model #${scan.modelId}). Bilgisayarda Yönet → Modeller'de görünür.`;
  }

  show('scanView');
  if (processing) startPolling(); else stopPolling();
}

function startPolling() {
  if (pollTimer) return;
  pollTimer = setInterval(() => {
    if (!currentScan) return stopPolling();
    api(`/api/scans/${currentScan.id}`).then(showScan).catch(() => { /* try again next time */ });
  }, 3000);
}

function stopPolling() {
  clearInterval(pollTimer);
  pollTimer = null;
}

async function refreshScan() {
  showScan(await api(`/api/scans/${currentScan.id}`));
}

async function uploadPhotos(files) {
  const scan = currentScan;
  const failed = [];
  setBusy(true);
  $('progress').hidden = false;
  $('progress').max = files.length;

  try {
    for (let i = 0; i < files.length; i++) {
      $('progress').value = i;
      $('uploadStatus').textContent = `Yükleniyor ${i + 1} / ${files.length}`;
      // Checked here too: the server cuts the connection for oversized files, which looks like a network error.
      if (files[i].size > MAX_PHOTO_BYTES) {
        failed.push(`${files[i].name}: Dosya 30 MB'tan büyük.`);
        continue;
      }
      const form = new FormData();
      form.append('photo', files[i]);
      try {
        const updated = await api(`/api/scans/${scan.id}/photos`, { method: 'POST', body: form });
        $('photoCount').textContent = `${updated.photoCount} fotoğraf`;
        currentScan = updated;
      } catch (error) {
        failed.push(`${files[i].name}: ${error.message}`);
      }
    }
    $('uploadStatus').textContent = `${files.length - failed.length} fotoğraf yüklendi.`;
    if (failed.length) message(`${failed.length} dosya yüklenemedi. ${failed[0]}`, true);
    else if (currentScan.photoCount < 40) message('İyi bir model için en az 40 fotoğraf önerilir.');
  } finally {
    $('progress').hidden = true;
    setBusy(false);
    await refreshScan();
  }
}

async function uploadModel(file) {
  if (file.size > MAX_MODEL_BYTES) throw new Error('Model dosyası 100 MB\'tan büyük.');
  setBusy(true);
  $('uploadStatus').textContent = 'Model yükleniyor ve hazırlanıyor…';
  try {
    const form = new FormData();
    form.append('model', file);
    showScan(await api(`/api/scans/${currentScan.id}/model`, { method: 'POST', body: form }));
  } finally {
    $('uploadStatus').textContent = '';
    setBusy(false);
  }
}

$('pairForm').addEventListener('submit', event => {
  event.preventDefault();
  run(async () => {
    await api('/api/pair', { method: 'POST', json: { code: $('code').value, deviceName: 'iPhone' } });
    $('code').value = '';
    await showList();
  });
});

$('newScanForm').addEventListener('submit', event => {
  event.preventDefault();
  run(async () => {
    const scan = await api('/api/scans', { method: 'POST', json: { name: $('scanName').value } });
    $('scanName').value = '';
    showScan(scan);
  });
});

$('photos').addEventListener('change', event => {
  const files = [...event.target.files];
  event.target.value = '';
  if (files.length && !busy) run(() => uploadPhotos(files));
});

$('modelFile').addEventListener('change', event => {
  const file = event.target.files[0];
  event.target.value = '';
  if (file && !busy) run(() => uploadModel(file));
});

$('process').addEventListener('click', () => run(async () => {
  showScan(await api(`/api/scans/${currentScan.id}/process`, { method: 'POST' }));
}));

$('scaleForm').addEventListener('submit', event => {
  event.preventDefault();
  const value = parseFloat(String($('longestSide').value).replace(',', '.'));
  if (!(value > 0)) return message('Geçerli bir ölçü girin (mm).', true);
  run(async () => {
    setBusy(true);
    try {
      showScan(await api(`/api/scans/${currentScan.id}/scale`, { method: 'POST', json: { longestSideMm: value } }));
    } finally {
      setBusy(false);
    }
  });
});

$('sendForm').addEventListener('submit', event => {
  event.preventDefault();
  const number = id => {
    const value = parseFloat(String($(id).value).replace(',', '.'));
    return value > 0 ? value : null;
  };
  if (!currentScan.longestSideMm &&
      !confirm('Gerçek ölçü girilmedi; model yanlış boyutta olabilir. Yine de gönderilsin mi?')) return;
  run(async () => {
    setBusy(true);
    try {
      const minutes = number('minutes');
      showScan(await api(`/api/scans/${currentScan.id}/send`, {
        method: 'POST',
        json: {
          name: $('modelName').value, notes: $('modelNotes').value,
          grams: number('grams'), minutes: minutes && Math.round(minutes)
        }
      }));
      message('Model envantere gönderildi.');
    } finally {
      setBusy(false);
    }
  });
});

$('delete').addEventListener('click', () => {
  if (!confirm('Bu tarama ve dosyaları silinsin mi?')) return;
  run(async () => {
    await api(`/api/scans/${currentScan.id}`, { method: 'DELETE' });
    await showList();
  });
});

$('back').addEventListener('click', () => run(showList));

if ('serviceWorker' in navigator) {
  navigator.serviceWorker.register('/sw.js').catch(() => { /* the app works without it */ });
}

run(async () => {
  const status = await api('/api/status');
  engine = { ready: status.engineReady, message: status.engineMessage };
  if (status.paired) await showList();
  else show('pairView');
});

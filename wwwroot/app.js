const $ = (selector) => document.querySelector(selector);

const elements = {
  status: $('#nav-status'),
  documentCount: $('#document-count'),
  chunkCount: $('#chunk-count'),
  documents: $('#document-list'),
  queryForm: $('#query-form'),
  question: $('#question'),
  askButton: $('#ask-button'),
  answer: $('#answer'),
  provider: $('#provider'),
  duration: $('#duration'),
  sources: $('#sources-list'),
  trace: $('#trace-list'),
  dialog: $('#ingest-dialog'),
  ingestForm: $('#ingest-form'),
  ingestError: $('#ingest-error')
};

const escapeHtml = (value) => String(value)
  .replaceAll('&', '&amp;')
  .replaceAll('<', '&lt;')
  .replaceAll('>', '&gt;')
  .replaceAll('"', '&quot;')
  .replaceAll("'", '&#039;');

async function request(url, options = {}) {
  const response = await fetch(url, {
    headers: { 'Content-Type': 'application/json', ...(options.headers || {}) },
    ...options
  });
  if (!response.ok) {
    const body = await response.json().catch(() => ({ error: 'Request failed.' }));
    throw new Error(body.error || `Request failed with ${response.status}.`);
  }
  return response.json();
}

async function loadWorkspace() {
  try {
    const [status, documents] = await Promise.all([request('/api/status'), request('/api/documents')]);
    elements.status.textContent = `${status.chunks} chunks ready`;
    elements.documentCount.textContent = status.documents;
    elements.chunkCount.textContent = `${status.chunks} searchable chunks`;
    elements.provider.textContent = status.generationProvider;
    renderDocuments(documents);
  } catch (error) {
    elements.status.textContent = 'Index unavailable';
    elements.answer.textContent = error.message;
  }
}

function renderDocuments(documents) {
  elements.documents.innerHTML = documents.slice(0, 5).map(document => `
    <div class="document-item" title="${escapeHtml(document.title)}">
      <span class="document-title">${escapeHtml(document.title)}</span>
      <span class="document-meta">${document.chunks} ${document.chunks === 1 ? 'chunk' : 'chunks'}</span>
    </div>
  `).join('');
}

function linkCitations(answer) {
  return escapeHtml(answer).replace(/\[(\d+)\]/g, '<a class="citation-link" href="#source-$1">[$1]</a>');
}

function renderSources(citations) {
  elements.sources.innerHTML = citations.map(citation => `
    <details class="source-card" id="source-${citation.index}">
      <summary>
        <span class="source-index">${citation.index}</span>
        <span class="source-name">${escapeHtml(citation.title)}</span>
        <span class="source-score">${citation.score.toFixed(3)}</span>
      </summary>
      <p class="source-passage">${escapeHtml(citation.passage)}</p>
    </details>
  `).join('');
}

function renderTrace(steps) {
  const highest = Math.max(...steps.map(step => step.finalScore), 0.001);
  elements.trace.innerHTML = steps.map(step => `
    <div class="trace-row" title="Dense ${step.denseScore} · Keyword ${step.keywordScore} · RRF ${step.fusionScore}">
      <span class="trace-title">${step.rank}. ${escapeHtml(step.title)}</span>
      <span class="trace-score">${step.finalScore.toFixed(3)}</span>
      <div class="trace-bar"><div class="trace-fill" style="width:${Math.max(4, step.finalScore / highest * 100)}%"></div></div>
    </div>
  `).join('');
}

async function ask(question) {
  elements.askButton.disabled = true;
  elements.answer.classList.add('loading');
  elements.answer.textContent = 'Retrieving and ranking evidence';
  elements.sources.innerHTML = '';
  elements.trace.innerHTML = '';
  elements.duration.textContent = '';

  try {
    const result = await request('/api/ask', {
      method: 'POST',
      body: JSON.stringify({ question, topK: 5 })
    });
    elements.answer.classList.remove('loading');
    elements.answer.innerHTML = linkCitations(result.answer);
    elements.provider.textContent = result.generatedBy;
    elements.duration.textContent = `${result.durationMs} ms`;
    renderSources(result.citations);
    renderTrace(result.retrievalTrace);
  } catch (error) {
    elements.answer.classList.remove('loading');
    elements.answer.textContent = error.message;
  } finally {
    elements.askButton.disabled = false;
  }
}

elements.queryForm.addEventListener('submit', event => {
  event.preventDefault();
  const question = elements.question.value.trim();
  if (question) ask(question);
});

document.querySelectorAll('[data-question]').forEach(button => {
  button.addEventListener('click', () => {
    elements.question.value = button.dataset.question;
    ask(button.dataset.question);
  });
});

function openDialog() {
  elements.ingestError.textContent = '';
  elements.dialog.showModal();
  $('#document-title').focus();
}

$('#open-ingest').addEventListener('click', openDialog);
$('#open-ingest-small').addEventListener('click', openDialog);
$('#close-ingest').addEventListener('click', () => elements.dialog.close());

elements.ingestForm.addEventListener('submit', async event => {
  event.preventDefault();
  elements.ingestError.textContent = 'Indexing document…';
  const data = new FormData(elements.ingestForm);
  try {
    await request('/api/documents', {
      method: 'POST',
      body: JSON.stringify({
        title: data.get('title'),
        source: data.get('source'),
        content: data.get('content')
      })
    });
    elements.ingestForm.reset();
    elements.dialog.close();
    await loadWorkspace();
  } catch (error) {
    elements.ingestError.textContent = error.message;
  }
});

loadWorkspace().then(() => {
  if (new URLSearchParams(window.location.search).get('demo') === '1') {
    ask(elements.question.value.trim());
  }
});

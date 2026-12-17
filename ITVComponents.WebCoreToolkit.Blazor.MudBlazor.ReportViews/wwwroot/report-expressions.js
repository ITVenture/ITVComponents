// Monaco editors for the expressions and texts with placeholders of the report designer.
// Monaco itself comes from BlazorMonaco (loader.js + editor.main.js, registered by AddReportViews / the WebPart).
// Completion and checks are answered by .NET (ExpressionEditor.razor): it knows the variables visible at the element.
// Without Monaco, create() returns false and the component falls back to a plain text field.

const LANG_EXPRESSION = 'itv-report-expression';
const LANG_TEMPLATE = 'itv-report-template';
const OWNER = 'itv-report';
const editors = new Map(); // model uri -> { dotnet }
let registered = false;

function monaco() {
    return window.monaco && window.monaco.editor ? window.monaco : null;
}

// editor.main.js defines window.monaco when its AMD modules are loaded: shortly after the page, not necessarily before
// the first editor is created
async function waitForMonaco(timeout) {
    const until = Date.now() + timeout;
    while (!monaco() && Date.now() < until) {
        await new Promise(r => setTimeout(r, 50));
    }
    return monaco();
}

function kindOf(m, kind) {
    switch (kind) {
        case 0: return m.languages.CompletionItemKind.Variable;
        case 1: return m.languages.CompletionItemKind.Property;
        case 2: return m.languages.CompletionItemKind.Keyword;
        case 3: return m.languages.CompletionItemKind.Value;
        default: return m.languages.CompletionItemKind.Constant;
    }
}

function register(m) {
    if (registered) return;
    registered = true;
    m.languages.register({ id: LANG_EXPRESSION });
    m.languages.register({ id: LANG_TEMPLATE });
    m.languages.setMonarchTokensProvider(LANG_EXPRESSION, {
        tokenizer: {
            root: [
                [/"([^"\\]|\\.)*"/, 'string'],
                [/\b(true|false|null)\b/, 'keyword'],
                [/-?\d+(\.\d+)?/, 'number'],
                [/[!.]/, 'delimiter'],
                [/[A-Za-z_][\w]*/, 'identifier']
            ]
        }
    });
    m.languages.setMonarchTokensProvider(LANG_TEMPLATE, {
        tokenizer: {
            root: [
                [/\{\{|\}\}/, ''],
                [/\{/, { token: 'delimiter.bracket', next: '@placeholder' }],
                [/[^{}]+/, '']
            ],
            placeholder: [
                [/\}/, { token: 'delimiter.bracket', next: '@pop' }],
                [/"([^"\\]|\\.)*"/, 'string'],
                [/:[^}]*/, 'type'],
                [/#\w+/, 'keyword'],
                [/\b(true|false|null)\b/, 'keyword'],
                [/-?\d+(\.\d+)?/, 'number'],
                [/[!.]/, 'delimiter'],
                [/[A-Za-z_][\w]*/, 'variable']
            ]
        }
    });
    for (const language of [LANG_EXPRESSION, LANG_TEMPLATE]) {
        m.languages.registerCompletionItemProvider(language, {
            triggerCharacters: ['.', '{', ':', '#'],
            provideCompletionItems: async (model, position) => {
                const entry = editors.get(model.uri.toString());
                if (!entry) return { suggestions: [] };
                let result;
                try {
                    result = await entry.dotnet.invokeMethodAsync('Complete', model.getValue(), model.getOffsetAt(position));
                } catch (e) {
                    console.warn('Report designer: the completion failed.', e);
                    return { suggestions: [] };
                }
                const start = model.getPositionAt(result.start);
                const end = model.getPositionAt(result.end);
                const range = new m.Range(start.lineNumber, start.column, end.lineNumber, end.column);
                return {
                    suggestions: result.items.map((item, i) => ({
                        label: item.label,
                        kind: kindOf(m, item.kind),
                        detail: item.detail,
                        insertText: item.label,
                        range,
                        sortText: String(i).padStart(5, '0')
                    }))
                };
            }
        });
    }
}

function setMarkers(m, editor, diagnostics) {
    const model = editor.getModel();
    if (!model) return;
    m.editor.setModelMarkers(model, OWNER, (diagnostics || []).map(d => {
        const s = model.getPositionAt(d.start);
        const e = model.getPositionAt(d.start + Math.max(d.length, 1));
        return {
            startLineNumber: s.lineNumber, startColumn: s.column,
            endLineNumber: e.lineNumber, endColumn: e.column,
            message: d.message,
            severity: d.severity === 1 ? m.MarkerSeverity.Error : m.MarkerSeverity.Warning
        };
    }));
}

export async function create(host, dotnet, options) {
    const m = await waitForMonaco(5000);
    if (!m || !host) return false;
    register(m);
    const template = !!options.template;
    const editor = m.editor.create(host, {
        value: options.value || '',
        language: template ? LANG_TEMPLATE : LANG_EXPRESSION,
        automaticLayout: true,
        minimap: { enabled: false },
        lineNumbers: 'off',
        glyphMargin: false,
        folding: false,
        lineDecorationsWidth: 4,
        lineNumbersMinChars: 0,
        scrollBeyondLastLine: false,
        wordWrap: template ? 'on' : 'off',
        fontSize: 13,
        renderLineHighlight: 'none',
        overviewRulerLanes: 0,
        hideCursorInOverviewRuler: true,
        scrollbar: { vertical: template ? 'auto' : 'hidden', horizontal: 'hidden', useShadows: false },
        // the property panel is narrow: the suggestions must not be cut off by it
        fixedOverflowWidgets: true,
        wordBasedSuggestions: 'off',
        quickSuggestions: { other: true, strings: true, comments: false },
        suggest: { showWords: false },
        contextmenu: false
    });
    if (!template) {
        // an expression is one line: Enter only accepts a suggestion
        editor.addCommand(m.KeyCode.Enter, () => { }, '!suggestWidgetVisible');
    }

    const entry = { dotnet, editor, timer: 0 };
    editors.set(editor.getModel().uri.toString(), entry);
    host.__itvExpressionEditor = entry;

    editor.onDidBlurEditorText(() => {
        dotnet.invokeMethodAsync('OnBlur', editor.getValue())
            .catch(e => console.warn('Report designer: the value could not be taken over.', e));
    });
    editor.onDidChangeModelContent(() => scheduleCheck(m, entry));
    scheduleCheck(m, entry);
    return true;
}

function scheduleCheck(m, entry) {
    clearTimeout(entry.timer);
    entry.timer = setTimeout(async () => {
        try {
            const diagnostics = await entry.dotnet.invokeMethodAsync('Check', entry.editor.getValue());
            setMarkers(m, entry.editor, diagnostics);
        } catch (e) {
            console.warn('Report designer: the expression could not be checked.', e);
        }
    }, 300);
}

export function setValue(host, value) {
    const entry = host && host.__itvExpressionEditor;
    if (entry && entry.editor.getValue() !== (value || '')) {
        entry.editor.setValue(value || '');
    }
}

export function recheck(host) {
    const m = monaco();
    const entry = host && host.__itvExpressionEditor;
    if (m && entry) scheduleCheck(m, entry);
}

export function dispose(host) {
    const entry = host && host.__itvExpressionEditor;
    if (!entry) return;
    clearTimeout(entry.timer);
    const model = entry.editor.getModel();
    if (model) editors.delete(model.uri.toString());
    entry.editor.dispose();
    if (model) model.dispose();
    host.__itvExpressionEditor = null;
}

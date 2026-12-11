const editors = new WeakMap();

function countLines(value) {
    return Math.max(1, (value.match(/\n/g)?.length ?? 0) + 1);
}

function renderLineNumbers(gutter, value) {
    const lineCount = countLines(value);
    let numbers = "";
    for (let line = 1; line <= lineCount; line++) {
        numbers += `${line}\n`;
    }

    gutter.textContent = numbers;
}

function syncScroll(editor) {
    editor.gutter.scrollTop = editor.textarea.scrollTop;
    editor.highlight.scrollTop = editor.textarea.scrollTop;
    editor.highlight.scrollLeft = editor.textarea.scrollLeft;
}

function resizeEditor(editor) {
    editor.textarea.style.height = "auto";
    const height = `${Math.max(520, editor.textarea.scrollHeight + 2)}px`;
    editor.textarea.style.height = height;
    editor.highlight.style.height = height;
    editor.gutter.style.height = height;
}

function notifyChanged(editor) {
    window.clearTimeout(editor.debounceTimer);
    editor.debounceTimer = window.setTimeout(() => {
        editor.dotNetReference.invokeMethodAsync("ConfigurationEditorChanged", editor.textarea.value);
    }, 120);
}

function getLanguageLabel(language) {
    return language === "json" ? "JSON" : "CFG";
}

function escapeHtml(value) {
    return value
        .replaceAll("&", "&amp;")
        .replaceAll("<", "&lt;")
        .replaceAll(">", "&gt;");
}

function readQuoted(value, start) {
    let index = start + 1;
    while (index < value.length) {
        if (value[index] === "\\" && index + 1 < value.length) {
            index += 2;
            continue;
        }

        if (value[index] === "\"") {
            return index + 1;
        }

        index++;
    }

    return value.length;
}

function highlightLine(line, language) {
    const commentIndex = language === "cfg" ? line.indexOf("//") : -1;
    const code = commentIndex >= 0 ? line.slice(0, commentIndex) : line;
    const comment = commentIndex >= 0 ? line.slice(commentIndex) : "";
    let html = "";
    let index = 0;

    while (index < code.length) {
        const char = code[index];
        if (char === "\"") {
            const end = readQuoted(code, index);
            const token = code.slice(index, end);
            const after = code.slice(end).trimStart();
            const cssClass = language === "json" && after.startsWith(":")
                ? "bsm-token-key"
                : "bsm-token-string";
            html += `<span class="${cssClass}">${escapeHtml(token)}</span>`;
            index = end;
            continue;
        }

        const rest = code.slice(index);
        const number = rest.match(/^[+-]?\d+(?:\.\d+)?/);
        if (number) {
            html += `<span class="bsm-token-number">${number[0]}</span>`;
            index += number[0].length;
            continue;
        }

        const word = rest.match(/^[A-Za-z_][A-Za-z0-9_]*/);
        if (word) {
            const token = word[0];
            const after = code.slice(index + token.length).trimStart();
            let cssClass = "";
            if (/^(class|template|difficulty)$/i.test(token)) {
                cssClass = "bsm-token-keyword";
            } else if (/^(true|false|yes|no)$/i.test(token)) {
                cssClass = "bsm-token-bool";
            } else if (after.startsWith("=") || after.startsWith(":")) {
                cssClass = "bsm-token-key";
            }

            html += cssClass
                ? `<span class="${cssClass}">${escapeHtml(token)}</span>`
                : escapeHtml(token);
            index += token.length;
            continue;
        }

        if ("{}[]();=,:".includes(char)) {
            html += `<span class="bsm-token-punctuation">${escapeHtml(char)}</span>`;
        } else {
            html += escapeHtml(char);
        }

        index++;
    }

    if (comment) {
        html += `<span class="bsm-token-comment">${escapeHtml(comment)}</span>`;
    }

    return html || " ";
}

function renderHighlight(editor) {
    const language = editor.language || "cfg";
    editor.highlight.innerHTML = editor.textarea.value
        .split("\n")
        .map(line => highlightLine(line, language))
        .join("\n");
}

export function create(element, dotNetReference, value, language) {
    destroy(element);

    const root = document.createElement("div");
    root.className = "bsm-local-editor";
    root.dataset.language = getLanguageLabel(language);

    const gutter = document.createElement("pre");
    gutter.className = "bsm-local-editor-gutter";
    gutter.setAttribute("aria-hidden", "true");

    const codePane = document.createElement("div");
    codePane.className = "bsm-local-editor-code";

    const highlight = document.createElement("pre");
    highlight.className = "bsm-local-editor-highlight";
    highlight.setAttribute("aria-hidden", "true");

    const textarea = document.createElement("textarea");
    textarea.className = "bsm-local-editor-input";
    textarea.value = value || "";
    textarea.spellcheck = false;
    textarea.autocapitalize = "off";
    textarea.autocomplete = "off";
    textarea.autocorrect = "off";
    textarea.setAttribute("aria-label", "Editable raw configuration");

    root.appendChild(gutter);
    codePane.appendChild(highlight);
    codePane.appendChild(textarea);
    root.appendChild(codePane);
    element.replaceChildren(root);

    const editor = {
        root,
        gutter,
        highlight,
        textarea,
        dotNetReference,
        language,
        debounceTimer: undefined
    };

    textarea.addEventListener("input", () => {
        renderLineNumbers(gutter, textarea.value);
        renderHighlight(editor);
        resizeEditor(editor);
        notifyChanged(editor);
    });

    textarea.addEventListener("scroll", () => syncScroll(editor));

    // Tab indents while editing. Escape releases Tab so keyboard users can leave
    // the editor (WCAG 2.1.2); focusing the editor again re-enables indenting.
    let tabIndents = true;
    textarea.addEventListener("focus", () => { tabIndents = true; });
    textarea.addEventListener("keydown", event => {
        if (event.key === "Escape") {
            tabIndents = false;
            return;
        }
        if (event.key === "Tab" && tabIndents && !event.shiftKey) {
            event.preventDefault();
            const start = textarea.selectionStart;
            const end = textarea.selectionEnd;
            textarea.setRangeText("    ", start, end, "end");
            textarea.dispatchEvent(new Event("input", { bubbles: true }));
        }
    });

    renderLineNumbers(gutter, textarea.value);
    renderHighlight(editor);
    resizeEditor(editor);
    editors.set(element, editor);
    return true;
}

export function setValue(element, value) {
    const editor = editors.get(element);
    if (!editor) {
        return false;
    }

    const nextValue = value || "";
    if (editor.textarea.value === nextValue) {
        return true;
    }

    editor.textarea.value = nextValue;
    renderLineNumbers(editor.gutter, nextValue);
    renderHighlight(editor);
    resizeEditor(editor);
    return true;
}

export function getValue(element) {
    return editors.get(element)?.textarea.value ?? "";
}

export function setLanguage(element, language) {
    const editor = editors.get(element);
    if (!editor) {
        return false;
    }

    editor.language = language;
    editor.root.dataset.language = getLanguageLabel(language);
    renderHighlight(editor);
    return true;
}

export function openSearch(element) {
    const editor = editors.get(element);
    if (!editor) {
        return false;
    }

    const query = window.prompt("Find text in configuration:");
    if (!query) {
        editor.textarea.focus();
        return true;
    }

    const value = editor.textarea.value;
    const startAt = editor.textarea.selectionEnd || 0;
    let index = value.indexOf(query, startAt);
    if (index < 0 && startAt > 0) {
        index = value.indexOf(query);
    }

    editor.textarea.focus();
    if (index >= 0) {
        editor.textarea.setSelectionRange(index, index + query.length);
    }

    return true;
}

export function destroy(element) {
    const editor = editors.get(element);
    if (!editor) {
        return;
    }

    window.clearTimeout(editor.debounceTimer);
    element.replaceChildren();
    editors.delete(element);
}

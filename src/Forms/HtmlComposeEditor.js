// 메일 쓰기 창의 HTML 편집기 (HtmlComposeEditor 가 https://compose.mailclient.invalid/editor.js 로 제공)
// - 본문(body)은 contenteditable. 내용이 바뀌면 innerHTML 을 창으로 보냄 ({type:'html'})
// - 줄 맨 앞에서 "*" + Space: 글머리 기호 목록으로 바꿈. 목록 항목에서 Tab/Shift+Tab: 들여쓰기/내어쓰기
// - 그림 붙여넣기: 창으로 보내 인라인 첨부(cid)로 만든 뒤 mailEditor.insertImage 로 넣음 ({type:'image'})
// - 파일 끌어 놓기: 창의 첨부 목록에 추가 ({type:'files'} + 파일 개체)
(() => {
    'use strict';
    const body = document.body;
    const post = (message, files) => files
        ? chrome.webview.postMessageWithAdditionalObjects(message, files)
        : chrome.webview.postMessage(message);

    // ---------- 커서 위치 (창이 넣어 둔 표시 위치, 없으면 맨 앞) ----------
    function placeInitialCaret() {
        const range = document.createRange();
        const marker = document.getElementById('mc-caret');
        if (marker) {
            range.setStartBefore(marker);
            marker.remove();
        } else {
            range.setStart(body, 0);
        }
        range.collapse(true);
        const sel = getSelection();
        sel.removeAllRanges();
        sel.addRange(range);
    }
    placeInitialCaret();

    // ---------- 바뀐 내용 보내기 ----------
    let pending = false;
    function sendHtml() {
        pending = false;
        post({ type: 'html', html: body.innerHTML });
    }
    new MutationObserver(() => {
        if (!pending) { pending = true; setTimeout(sendHtml, 0); }
    }).observe(body, { subtree: true, childList: true, characterData: true, attributes: true });

    // ---------- "* " → 글머리 기호 목록 ----------
    const isBlock = n => n.nodeType === 1 && !/^inline/.test(getComputedStyle(n).display);

    /** node 앞에 같은 줄의 글자(또는 그림)가 없으면 true. 줄은 블록 요소나 <br> 로 나뉨 */
    function atLineStart(node) {
        for (let n = node; n && n !== body; n = n.parentNode) {
            if (n !== node && isBlock(n)) return true;
            for (let p = n.previousSibling; p; p = p.previousSibling) {
                if (p.nodeName === 'BR' || isBlock(p)) return true;
                if (p.nodeName === 'IMG' || p.textContent.length > 0) return false;
            }
        }
        return true;
    }

    body.addEventListener('input', e => {
        if (e.inputType !== 'insertText' || e.data !== ' ') return;
        const sel = getSelection();
        if (!sel.isCollapsed) return;
        const node = sel.anchorNode, offset = sel.anchorOffset;
        if (!node || node.nodeType !== 3) return;
        if (!/^\*[  ]$/.test(node.data.slice(0, offset))) return;
        if (!atLineStart(node)) return;
        if (node.parentElement && node.parentElement.closest('li')) return;   // 이미 목록 안

        const range = document.createRange();
        range.setStart(node, 0);
        range.setEnd(node, offset);
        sel.removeAllRanges();
        sel.addRange(range);
        document.execCommand('delete');                  // "* " 지우기 (Ctrl+Z 로 되돌릴 수 있음)
        document.execCommand('insertUnorderedList');     // <ul><li>
    });

    // ---------- 목록 항목에서 Tab: 들여쓰기(한 단계 아래 목록), Shift+Tab: 내어쓰기 ----------
    body.addEventListener('keydown', e => {
        if (e.key !== 'Tab' || e.ctrlKey || e.altKey || e.metaKey || e.isComposing) return;
        const sel = getSelection();
        const node = sel.rangeCount ? sel.getRangeAt(0).startContainer : null;
        const el = node && (node.nodeType === 1 ? node : node.parentElement);
        if (!el || !el.closest('li') || !body.contains(el)) return;   // 목록 밖의 Tab 은 그대로
        e.preventDefault();
        document.execCommand(e.shiftKey ? 'outdent' : 'indent');   // Ctrl+Z 로 되돌릴 수 있음
    });

    // ---------- 그림 붙여넣기 ----------
    body.addEventListener('paste', e => {
        const data = e.clipboardData;
        if (!data || data.types.includes('text/html')) return;   // HTML 은 그대로 붙여넣기
        const item = [...data.items].find(i => i.kind === 'file' && i.type.startsWith('image/'));
        if (!item) return;
        e.preventDefault();
        const reader = new FileReader();
        reader.onload = () => post({ type: 'image', dataUrl: reader.result });
        reader.readAsDataURL(item.getAsFile());
    });

    // ---------- 파일 끌어 놓기 → 첨부 ----------
    const hasFiles = e => e.dataTransfer && [...e.dataTransfer.types].includes('Files');
    document.addEventListener('dragover', e => {
        if (!hasFiles(e)) return;
        e.preventDefault();
        e.dataTransfer.dropEffect = 'copy';
    });
    document.addEventListener('drop', e => {
        if (!hasFiles(e)) return;
        e.preventDefault();
        post({ type: 'files' }, e.dataTransfer.files);
    });

    // ---------- 창에서 부르는 기능 ----------
    window.mailEditor = {
        insertImage(url) {
            body.focus();
            document.execCommand('insertImage', false, url);
        },
        focus() {
            body.focus();
        },
        html() {
            return body.innerHTML;
        }
    };
})();

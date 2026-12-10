const ROLE_LABELS = {
    Leader: "Руководитель",
    Developer: "Разработчик",
    Tester: "Тестировщик"
};

const STATUS_LABELS = {
    New: "Новый",
    InProgress: "В работе",
    OnReview: "На ревью",
    Closed: "Закрыт"
};

const AUTH_STORAGE_KEY = "studentTrackerAuthSession";
const AUTH_PAGE = "SCREEN_AUTH.html";
let refreshPromise = null;

function getAuthSession() {
    try {
        const raw = localStorage.getItem(AUTH_STORAGE_KEY);
        return raw ? JSON.parse(raw) : null;
    } catch {
        return null;
    }
}

function setAuthSession(session) {
    localStorage.setItem(AUTH_STORAGE_KEY, JSON.stringify(session));
}

function clearAuthSession() {
    localStorage.removeItem(AUTH_STORAGE_KEY);
}

function isOnAuthPage() {
    return window.location.pathname.toLowerCase().endsWith(`/${AUTH_PAGE.toLowerCase()}`);
}

function redirectToAuth() {
    if (isOnAuthPage()) {
        return;
    }
    const current = window.location.pathname.split("/").pop() || "SCREEN_PROJECTS_AND_INVITES.html";
    const returnUrl = `${current}${window.location.search}`;
    window.location.replace(`${AUTH_PAGE}?returnUrl=${encodeURIComponent(returnUrl)}`);
}

async function refreshAuthSession() {
    if (refreshPromise) {
        return refreshPromise;
    }

    refreshPromise = (async () => {
        const current = getAuthSession();
        if (!current?.token) {
            clearAuthSession();
            redirectToAuth();
            throw new Error("Требуется авторизация.");
        }

        const response = await fetch("/api/auth/refresh", {
            method: "POST",
            headers: {
                Authorization: `Bearer ${current.token}`
            }
        });

        if (!response.ok) {
            clearAuthSession();
            redirectToAuth();
            throw new Error("Сессия истекла. Войдите снова.");
        }

        const updated = await response.json();
        setAuthSession(updated);
        return updated;
    })();

    try {
        return await refreshPromise;
    } finally {
        refreshPromise = null;
    }
}

async function logout() {
    const current = getAuthSession();
    if (current?.token) {
        try {
            await fetch("/api/auth/logout", {
                method: "POST",
                headers: {
                    Authorization: `Bearer ${current.token}`
                }
            });
        } catch {
            // Ignore network errors during logout cleanup.
        }
    }
    clearAuthSession();
    window.location.replace(AUTH_PAGE);
}

async function apiRequest(path, { responseType, ...options } = {}) {
    const headers = new Headers(options.headers);
    if (options.body && !headers.has("Content-Type")) {
        headers.set("Content-Type", "application/json");
    }

    const isAuthEndpoint =
        path.startsWith("/auth/login") ||
        path.startsWith("/auth/register") ||
        path.startsWith("/auth/refresh");

    if (!isAuthEndpoint) {
        let session = getAuthSession();
        if (!session?.token) {
            redirectToAuth();
            throw new Error("Требуется авторизация.");
        }

        const expiresAtMs = Date.parse(session.expiresAt);
        const refreshWindowMs = (session.refreshBeforeSeconds || 900) * 1000;

        if (Number.isFinite(expiresAtMs)) {
            const remainingMs = expiresAtMs - Date.now();
            if (remainingMs <= 0) {
                clearAuthSession();
                redirectToAuth();
                throw new Error("Сессия истекла. Войдите снова.");
            }
            if (remainingMs <= refreshWindowMs) {
                session = await refreshAuthSession();
            }
        }

        headers.set("Authorization", `Bearer ${session.token}`);
    }

    const response = await fetch(`/api${path}`, { ...options, headers });

    if (!isAuthEndpoint && response.headers.get("X-Token-Refresh-Recommended") === "true") {
        refreshAuthSession().catch(() => {});
    }

    if (response.status === 401 && !isAuthEndpoint) {
        clearAuthSession();
        redirectToAuth();
        throw new Error("Сессия истекла. Войдите снова.");
    }

    if (response.status === 204) {
        return null;
    }

    if (response.ok && responseType === "blob") {
        return response.blob();
    }

    const data = await response.json().catch(() => null);

    if (!response.ok) {
        const fields = data?.errors || {};
        const details = Object.values(fields).flat().filter(message => typeof message === "string");
        const message = details.join(" ") || data?.detail || data?.title || data?.message || ("Ошибка " + response.status);
        throw Object.assign(new Error(message), { status: response.status, fields });
    }

    return data;
}

function createCommandSender() {
    let retry;
    return async (path, method, data) => {
        const body = data === undefined ? undefined : JSON.stringify(data);
        if (!retry || retry.path !== path || retry.method !== method || retry.body !== body) {
            const randomBytes = crypto.getRandomValues(new Uint8Array(16));
            const key = Array.from(randomBytes, byte => byte.toString(16).padStart(2, "0")).join("");
            retry = { path, method, body, key };
        }
        const command = retry;
        try {
            const result = await apiRequest(path, { method, body, headers: { "Idempotency-Key": command.key } });
            if (retry === command) retry = undefined;
            return result;
        } catch (error) {
            if (retry === command && error.status >= 400 && error.status < 500) {
                retry = undefined;
            }
            throw error;
        }
    };
}

function showFormError(form, error) {
    let box = form.querySelector(".form-error");
    if (!box && error) {
        box = document.createElement("p");
        box.className = "form-error";
        box.setAttribute("role", "alert");
        const actions = form.querySelector(".modal-actions, .comment-actions");
        if (actions) {
            actions.before(box);
        } else {
            form.prepend(box);
        }
    }
    const fields = Object.keys(error?.fields || {}).map(name => name.split(".").pop().toLowerCase());
    for (const field of form.querySelectorAll("[name]")) {
        if (fields.includes(field.name.toLowerCase())) {
            field.setAttribute("aria-invalid", "true");
        } else {
            field.removeAttribute("aria-invalid");
        }
    }
    if (box) {
        box.textContent = error?.message || "";
        box.hidden = !error;
    }
}

function bindCommandForm(form, submit, onConflict) {
    const send = createCommandSender();
    const dialog = form.closest("dialog");
    let busy = false;
    for (const control of form.querySelectorAll('button[value="cancel"]')) {
        control.type = "button";
        control.addEventListener("click", () => {
            if (!busy) dialog?.close();
        });
    }
    dialog?.addEventListener("cancel", event => {
        if (busy) event.preventDefault();
    });
    dialog?.addEventListener("close", () => showFormError(form));
    form.addEventListener("submit", async event => {
        event.preventDefault();
        if (busy) return;
        busy = true;
        form.setAttribute("aria-busy", "true");
        const submitter = event.submitter || form.querySelector('[type="submit"]');
        if (submitter) submitter.disabled = true;
        showFormError(form);
        try {
            await submit(new FormData(form), send);
        } catch (error) {
            showFormError(form, error);
            if (error.status === 409 && onConflict) {
                try {
                    await onConflict();
                } catch (reloadError) {
                    showFormError(form, new Error(error.message + " " + reloadError.message));
                }
            }
        } finally {
            if (submitter) submitter.disabled = false;
            form.removeAttribute("aria-busy");
            busy = false;
        }
    });
}

const ATTACHMENT_ACCEPT = ".txt,.log,.json,.png,.jpg,.jpeg,.webp";

async function encodeFiles(files) {
    const selected = Array.from(files || []).filter(file => file?.name);
    if (selected.length > 10 || selected.some(file => file.size < 1 || file.size > 10 * 1024 * 1024)) {
        throw new Error("Можно приложить до 10 файлов размером от 1 байта до 10 МиБ каждый.");
    }
    return Promise.all(selected.map(file => new Promise((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => resolve({ fileName: file.name, content: reader.result.split(",", 2)[1] });
        reader.onerror = () => reject(new Error("Не удалось прочитать файл «" + file.name + "»."));
        reader.readAsDataURL(file);
    })));
}

async function downloadAttachment(id, fileName) {
    const blob = await apiRequest("/attachments/" + encodeURIComponent(id), { responseType: "blob" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName;
    document.body.append(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
}

function escapeHtml(value) {
    return String(value ?? "")
        .replaceAll("&", "&amp;")
        .replaceAll("<", "&lt;")
        .replaceAll(">", "&gt;")
        .replaceAll('"', "&quot;")
        .replaceAll("'", "&#39;");
}

function formatDate(isoString) {
    if (!isoString) {
        return "Не задан";
    }
    if (/^\d{4}-\d{2}-\d{2}$/.test(isoString)) {
        return isoString.split("-").reverse().join(".");
    }
    return new Date(isoString).toLocaleDateString("ru-RU");
}

function formatDateTime(isoString) {
    if (!isoString) {
        return "";
    }
    return new Date(isoString).toLocaleString("ru-RU", {
        day: "2-digit",
        month: "2-digit",
        hour: "2-digit",
        minute: "2-digit"
    });
}

function getQueryParam(name) {
    return new URLSearchParams(window.location.search).get(name);
}

async function loadCurrentUser(selector = "#profile-username") {
    const logoutBtn = document.getElementById("logout-btn");
    if (logoutBtn && !logoutBtn.dataset.bound) {
        logoutBtn.dataset.bound = "true";
        logoutBtn.addEventListener("click", () => logout());
    }

    const user = await apiRequest("/users/me");
    const el = document.querySelector(selector);
    if (el && user) {
        el.textContent = `@${user.username}`;
    }
    return user;
}

function bindDialog(dialog, openBtn, closeBtns) {
    if (!dialog) {
        return;
    }
    if (openBtn) {
        openBtn.addEventListener("click", () => dialog.showModal());
    }
    for (const btn of closeBtns) {
        if (btn) {
            btn.addEventListener("click", () => {
                if (!dialog.querySelector('form[aria-busy="true"]')) dialog.close();
            });
        }
    }
}

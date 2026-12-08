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

async function apiRequest(path, options = {}) {
    const headers = { ...(options.headers || {}) };
    if (options.body && !headers["Content-Type"]) {
        headers["Content-Type"] = "application/json";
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

        headers["Authorization"] = `Bearer ${session.token}`;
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

    const text = await response.text();
    const data = text ? JSON.parse(text) : null;

    if (!response.ok) {
        const message = data?.title || data?.message || `Ошибка ${response.status}`;
        throw new Error(message);
    }

    return data;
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
            btn.addEventListener("click", () => dialog.close());
        }
    }
}

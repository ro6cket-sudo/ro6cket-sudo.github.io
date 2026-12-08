const loginForm = document.getElementById("login-form");
const registerForm = document.getElementById("register-form");
const loginError = document.getElementById("login-error");
const registerError = document.getElementById("register-error");
const authTitle = document.getElementById("auth-title");
const authSubtitle = document.getElementById("auth-subtitle");
const windowTitle = document.getElementById("window-title");
const switchHint = document.getElementById("auth-switch-hint");
const switchButton = document.getElementById("switch-auth-mode");

let currentMode = "login";

function getSafeReturnUrl() {
    const raw = getQueryParam("returnUrl");
    if (!raw || raw.includes("://") || raw.startsWith("//") || raw.toLowerCase().startsWith("screen_auth.html")) {
        return "SCREEN_PROJECTS_AND_INVITES.html";
    }
    return raw;
}

function resetPasswordToggles(form) {
    for (const btn of form.querySelectorAll("[data-toggle-password]")) {
        const input = btn.closest(".password-row")?.querySelector("input");
        if (input) {
            input.type = "password";
        }
        btn.textContent = "Показать";
        btn.setAttribute("aria-pressed", "false");
    }
}

function setAuthMode(mode) {
    currentMode = mode === "register" ? "register" : "login";
    const isLogin = currentMode === "login";

    loginForm.hidden = !isLogin;
    registerForm.hidden = isLogin;

    loginError.hidden = true;
    registerError.hidden = true;
    resetPasswordToggles(loginForm);
    resetPasswordToggles(registerForm);

    if (isLogin) {
        authTitle.textContent = "Вход в систему";
        authSubtitle.textContent = "Войдите, чтобы работать с проектами и тикетами";
        windowTitle.textContent = "Вход — StudentTracker";
        document.title = "Вход — StudentTracker";
        switchHint.textContent = "Нет аккаунта?";
        switchButton.textContent = "Зарегистрироваться →";
    } else {
        authTitle.textContent = "Регистрация аккаунта";
        authSubtitle.textContent = "Создайте профиль для участия в проектах";
        windowTitle.textContent = "Регистрация — StudentTracker";
        document.title = "Регистрация — StudentTracker";
        switchHint.textContent = "Уже есть аккаунт?";
        switchButton.textContent = "Войти →";
    }
}

switchButton.addEventListener("click", () => {
    setAuthMode(currentMode === "login" ? "register" : "login");
});

for (const button of document.querySelectorAll("[data-toggle-password]")) {
    button.addEventListener("click", () => {
        const input = button.closest(".password-row")?.querySelector("input");
        if (!input) {
            return;
        }
        const reveal = input.type === "password";
        input.type = reveal ? "text" : "password";
        button.textContent = reveal ? "Скрыть" : "Показать";
        button.setAttribute("aria-pressed", String(reveal));
    });
}

loginForm.addEventListener("submit", async (event) => {
    event.preventDefault();
    loginError.hidden = true;

    const submitBtn = loginForm.querySelector('button[type="submit"]');
    submitBtn.disabled = true;

    const formData = new FormData(loginForm);
    const payload = {
        login: formData.get("login")?.toString().trim() || "",
        password: formData.get("password")?.toString() || ""
    };

    try {
        const auth = await apiRequest("/auth/login", {
            method: "POST",
            body: JSON.stringify(payload)
        });
        setAuthSession(auth);
        window.location.replace(getSafeReturnUrl());
    } catch (error) {
        loginError.textContent = error.message;
        loginError.hidden = false;
        submitBtn.disabled = false;
    }
});

registerForm.addEventListener("submit", async (event) => {
    event.preventDefault();
    registerError.hidden = true;

    const submitBtn = registerForm.querySelector('button[type="submit"]');
    submitBtn.disabled = true;

    const formData = new FormData(registerForm);
    const payload = {
        username: formData.get("username")?.toString().trim() || "",
        fullName: formData.get("fullName")?.toString().trim() || "",
        email: formData.get("email")?.toString().trim() || "",
        password: formData.get("password")?.toString() || ""
    };

    try {
        const auth = await apiRequest("/auth/register", {
            method: "POST",
            body: JSON.stringify(payload)
        });
        setAuthSession(auth);
        window.location.replace(getSafeReturnUrl());
    } catch (error) {
        registerError.textContent = error.message;
        registerError.hidden = false;
        submitBtn.disabled = false;
    }
});

const existing = getAuthSession();
if (existing?.token && Date.parse(existing.expiresAt) > Date.now()) {
    window.location.replace(getSafeReturnUrl());
} else {
    setAuthMode(getQueryParam("mode") === "register" ? "register" : "login");
}

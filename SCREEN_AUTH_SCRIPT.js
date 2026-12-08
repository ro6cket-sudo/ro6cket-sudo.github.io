const tabLogin = document.getElementById("tab-login");
const tabRegister = document.getElementById("tab-register");
const loginForm = document.getElementById("login-form");
const registerForm = document.getElementById("register-form");
const loginError = document.getElementById("login-error");
const registerError = document.getElementById("register-error");

function getSafeReturnUrl() {
    const raw = getQueryParam("returnUrl");
    if (!raw || raw.includes("://") || raw.startsWith("//") || raw.toLowerCase().startsWith("screen_auth.html")) {
        return "SCREEN_PROJECTS_AND_INVITES.html";
    }
    return raw;
}

function switchTab(mode) {
    const isLogin = mode === "login";
    loginForm.hidden = !isLogin;
    registerForm.hidden = isLogin;

    tabLogin.classList.toggle("dark", !isLogin);
    tabRegister.classList.toggle("dark", isLogin);
    tabLogin.setAttribute("aria-selected", String(isLogin));
    tabRegister.setAttribute("aria-selected", String(!isLogin));

    loginError.hidden = true;
    registerError.hidden = true;
}

tabLogin.addEventListener("click", () => switchTab("login"));
tabRegister.addEventListener("click", () => switchTab("register"));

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
}

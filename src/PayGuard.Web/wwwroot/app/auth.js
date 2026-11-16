/* 
   JS  PayGuard  Auth (Login/Register)
   Registration: NIN-only → Set Email + OTP → Set Phone + OTP → Create Username + Password
   Login: Username OR Email + Password (with reveal eye)
    */

function renderLogin() {
    state.view = 'login';
    document.getElementById('app').innerHTML =
    '<div class="login-page"><div class="login-card">'+
        '<div class="logo"><img class="logo-icon" src="favicon.svg" width="40" height="40" alt=""><div><h1 class="brand-word">payguard</h1></div></div>'+
        '<p class="subtitle">Sign in or register to protect your escrow transaction</p>'+
        '<div class="login-tabs">'+
            '<button class="login-tab active" id="loginTabLogin" onclick="showLoginForm()">Sign In</button>'+
            '<button class="login-tab" id="loginTabRegister" onclick="showRegisterForm()">Register</button>'+
        '</div>'+
        '<div id="loginFormContainer">'+
            '<form id="loginForm">'+
                '<div class="form-group"><label>Email or Username</label><input type="text" id="loginEmail" required placeholder="email@example.com or username" autocomplete="username"><div class="field-error" id="FE_loginEmail"></div></div>'+
                '<div class="form-group"><label>Password</label><div class="pw-wrapper"><input type="password" id="loginPassword" required placeholder="Enter your password" autocomplete="current-password"><button type="button" class="pw-toggle" onclick="togglePwReveal(\'loginPassword\', this)" tabindex="-1" aria-label="Toggle password visibility">&#128065;</button></div><div class="field-error" id="FE_loginPassword"></div></div>'+
                '<button type="submit" class="btn btn-primary btn-full btn-lg" id="loginBtn">Sign In</button>'+
                '<div style="text-align:center;margin-top:12px"><button type="button" class="btn btn-ghost btn-sm" onclick="showForgotPassword()" style="color:var(--accent);font-size:12px">Forgot Password?</button></div>'+
            '</form>'+
        '<p id="loginError" style="display:none;color:var(--danger);font-size:13px;margin-top:12px"></p>'+
    '</div></div>';

    $('loginForm').addEventListener('submit', async e => {
        e.preventDefault();
        const btn = $('loginBtn'), err = $('loginError');
        btn.disabled = true; btn.innerHTML = '<span class="spinner-sm"></span> Signing in...';
        err.style.display = 'none';
        clearFieldErrors();
        const res = await apiPost('/auth/login', { 
            login: $('loginEmail').value, 
            password: $('loginPassword').value,
            deviceId: getDeviceId(),
        });
        if (res) {
            state.token = res.accessToken;
            state.refreshToken = res.refreshToken;
            // Fresh login tokens are minted with roles.FirstOrDefault() = Buyer (the
            // default view), so the UI must match the JWT. Picking Seller here would
            // render the seller view with a Buyer token → 403 "Access denied." on
            // seller-gated endpoints. Use the role toggle to switch (it re-mints a
            // proper Seller token via /auth/switch-role).
            state.activeRole = 'Buyer';
            localStorage.setItem('pg_test_token', res.accessToken);
            localStorage.setItem('pg_test_refresh', res.refreshToken);
            localStorage.setItem('pg_test_role', state.activeRole);
            toast('Welcome back, '+res.firstName+'!', 'success');
            verifyAndLoad();
        } else {
            if (state.lastValidationErrors) {
                showFieldErrors(state.lastValidationErrors);
                err.textContent = 'Please correct the errors above.';
            } else {
                err.textContent = 'Invalid login or password';
            }
            err.style.display = 'block';
            btn.disabled = false; btn.textContent = 'Sign In';
        }
    });
}

function showLoginForm() {
    clearFieldErrors();
    document.querySelectorAll('.login-tab').forEach(t=>t.classList.remove('active'));
    $('loginTabLogin').classList.add('active');
    $('loginFormContainer').innerHTML =
        '<form id="loginForm">'+
            '<div class="form-group"><label>Email or Username</label><input type="text" id="loginEmail" required placeholder="email@example.com or username" autocomplete="username"><div class="field-error" id="FE_loginEmail"></div></div>'+
            '<div class="form-group"><label>Password</label><div class="pw-wrapper"><input type="password" id="loginPassword" required placeholder="Enter your password" autocomplete="current-password"><button type="button" class="pw-toggle" onclick="togglePwReveal(\'loginPassword\', this)" tabindex="-1" aria-label="Toggle password visibility">&#128065;</button></div><div class="field-error" id="FE_loginPassword"></div></div>'+
            '<button type="submit" class="btn btn-primary btn-full btn-lg" id="loginBtn">Sign In</button>'+
            '<div style="text-align:center;margin-top:12px"><button type="button" class="btn btn-ghost btn-sm" onclick="showForgotPassword()" style="color:var(--accent);font-size:12px">Forgot Password?</button></div>'+
        '</form>'+
        '<p id="loginError" style="display:none;color:var(--danger);font-size:13px;margin-top:12px"></p>';
    $('loginForm').addEventListener('submit', async e => {
        e.preventDefault();
        const btn = $('loginBtn'), err = $('loginError');
        btn.disabled = true; btn.innerHTML = '<span class="spinner-sm"></span> Signing in...';
        err.style.display = 'none';
        clearFieldErrors();
        const res = await apiPost('/auth/login', { 
            login: $('loginEmail').value, 
            password: $('loginPassword').value,
            deviceId: getDeviceId(),
        });
        if (res) {
            state.token = res.accessToken;
            state.refreshToken = res.refreshToken;
            // Fresh login tokens are minted with roles.FirstOrDefault() = Buyer (the
            // default view), so the UI must match the JWT. Picking Seller here would
            // render the seller view with a Buyer token → 403 "Access denied." on
            // seller-gated endpoints. Use the role toggle to switch (it re-mints a
            // proper Seller token via /auth/switch-role).
            state.activeRole = 'Buyer';
            localStorage.setItem('pg_test_token', res.accessToken);
            localStorage.setItem('pg_test_refresh', res.refreshToken);
            localStorage.setItem('pg_test_role', state.activeRole);
            toast('Welcome back, '+res.firstName+'!', 'success');
            verifyAndLoad();
        } else {
            if (state.lastValidationErrors) {
                showFieldErrors(state.lastValidationErrors);
                err.textContent = 'Please correct the errors above.';
            } else {
                err.textContent = 'Invalid login or password';
            }
            err.style.display = 'block';
            btn.disabled = false; btn.textContent = 'Sign In';
        }
    });
}

// ── Password Reveal Toggle ──────────────────────────────────────
function togglePwReveal(inputId, btn) {
    const inp = document.getElementById(inputId);
    if (!inp) return;
    if (inp.type === 'password') {
        inp.type = 'text';
        btn.innerHTML = '&#128064;'; // eye-slash
        btn.classList.add('revealed');
    } else {
        inp.type = 'password';
        btn.innerHTML = '&#128065;'; // eye
        btn.classList.remove('revealed');
    }
}

// ── Multi-Step Registration ─────────────────────────────────────

/* State for registration steps */
let regState = {};
const ACCEPTANCE_CONTRACT_VERSION = 'v1.0';
let currentContractVersion = ACCEPTANCE_CONTRACT_VERSION;

// Persist registration progress in sessionStorage so page refresh doesn't lose it
const REG_STORAGE_KEY = 'pg_reg_state';

function saveRegProgress() {
    try {
        sessionStorage.setItem(REG_STORAGE_KEY, JSON.stringify(regState));
    } catch(e) { /* ignore quota errors */ }
}

function clearRegProgress() {
    try { sessionStorage.removeItem(REG_STORAGE_KEY); } catch(e) { /* ignore */ }
}

function loadRegProgress() {
    try {
        var saved = sessionStorage.getItem(REG_STORAGE_KEY);
        return saved ? JSON.parse(saved) : null;
    } catch(e) { return null; }
}

function restartRegistration() {
    regState = {};
    clearRegProgress();
    clearFieldErrors();
    showRegStep1();
    toast('Registration restarted', 'info');
}

function showRegisterForm() {
    clearFieldErrors();
    document.querySelectorAll('.login-tab').forEach(t=>t.classList.remove('active'));
    $('loginTabRegister').classList.add('active');
    showRegContract();
}

async function showRegContract() {
    // Render the exact version served by the backend so the web contract cannot
    // drift from the mobile/API contract. If the contract cannot be loaded, keep
    // registration blocked rather than showing terms the server will reject.
    const contract = await apiGet('/consent/current', {silent: true});
    if (!contract || !Array.isArray(contract.sections) || !contract.version) {
        $('loginFormContainer').innerHTML =
            '<div class="consent-contract"><h3>Contract unavailable</h3>'+
            '<p class="consent-contract-intro">We could not load the current Acceptance and Usage Contract. Please try again.</p>'+
            '<button type="button" class="btn btn-primary btn-full" onclick="showRegContract()">Try again</button>'+
            '<button type="button" class="btn btn-ghost btn-full" id="regContractBack">Not now</button></div>';
        $('regContractBack').addEventListener('click', showLoginForm);
        return;
    }

    currentContractVersion = String(contract.version);
    const sections = contract.sections.map(section =>
        '<h4>'+esc(section.heading)+'</h4><p>'+esc(section.body)+'</p>'
    ).join('');
    const minimum = Number(contract.faceMatchMinimumPercent) || 80;

    $('loginFormContainer').innerHTML =
        '<div class="consent-contract">'+
            '<div class="consent-contract-eyebrow">BEFORE YOU START · '+esc(contract.version)+'</div>'+
            '<h3>'+esc(contract.title)+'</h3>'+
            '<p class="consent-contract-intro">Review this contract before creating your PayGuard account.</p>'+
            '<div class="consent-contract-scroll" id="regContractScroll" tabindex="0" role="document" aria-label="'+esc(contract.title)+'">'+
                '<div class="consent-contract-notice"><strong>Your identity is part of the service</strong><span>PayGuard requires identity verification before account creation can proceed.</span></div>'+
                sections.replace('minimum match threshold of 80%', 'minimum match threshold of '+minimum+'%')+
                '<div class="consent-contract-end"><strong>END OF CONTRACT</strong><span>Reach the end to activate registration.</span></div>'+ 
            '</div>'+ 
            '<p id="regContractHint" class="consent-contract-hint">Scroll to the end to activate Agree and Continue</p>'+ 
            '<button type="button" class="btn btn-primary btn-full btn-lg" id="regContractBtn" disabled>Agree and Continue</button>'+ 
            '<button type="button" class="btn btn-ghost btn-full" id="regContractBack">Not now</button>'+ 
        '</div>';

    const scroll = $('regContractScroll'), btn = $('regContractBtn'), hint = $('regContractHint');
    const sync = () => {
        const distance = scroll.scrollHeight - (scroll.scrollTop + scroll.clientHeight);
        const ready = distance <= 24;
        btn.disabled = !ready;
        btn.setAttribute('aria-disabled', String(!ready));
        if (hint) hint.style.display = ready ? 'none' : 'block';
    };
    scroll.addEventListener('scroll', sync, {passive: true});
    sync();
    btn.addEventListener('click', () => {
        if (btn.disabled) return;
        // Acceptance starts a new registration. Do not attach a fresh consent event
        // to an older pending token or silently resume a flow accepted under another
        // contract version.
        regState = {};
        clearRegProgress();
        showRegStep1();
    });
    $('regContractBack').addEventListener('click', showLoginForm);
}

/* Registration starts only after the contract gate above. */
function showRegisterFormLegacyResume() {
    clearFieldErrors();
    // Check if there's saved registration progress to resume
    var saved = loadRegProgress();
    if (saved && saved.registrationToken) {
        // Never keep the raw NIN in sessionStorage. Migrate older saved state
        // to the last-four display value and scrub the original field.
        if (saved.nin) {
            saved.ninLast4 = String(saved.nin).slice(-4);
            delete saved.nin;
        }
        regState = saved;
        saveRegProgress();
        if (regState.step === 6) {
            showRegStep6(); // credentials setup
        } else if (regState.step === 5 && regState.phone) {
            showRegStep5(); // phone OTP entry
        } else if (regState.step === 4) {
            showRegStep4(); // phone number entry
        } else if (regState.step === 3 && regState.email) {
            showRegStep3(); // email OTP entry
        } else if (regState.step === 2 && !regState.email) {
            // NIN verified but identity confirmation not yet acknowledged — show it again
            showRegNinConfirm();
        } else {
            showRegStep2(); // have token but no email yet
        }
        toast('Resuming your registration...', 'info');
        return;
    }
    
    regState = {};
    clearRegProgress();
    showRegStep1();
}

// Step 1: NIN + consent to verify with NIMC
function showRegStep1() {
    $('loginFormContainer').innerHTML =
        '<form id="registerForm">'+
            '<div style="margin-bottom:16px">'+
                '<h3 style="margin:0 0 4px">Step 1 of 6: Create Account</h3>'+
                '<p style="color:var(--text-muted);font-size:12px;margin:0">Enter your NIN to get started. Your NIN is verified with NIMC to retrieve your name and photograph for identity verification.</p>'+
            '</div>'+
            '<div class="form-group"><label>NIN (11 digits)</label><input type="text" id="regNin" placeholder="91234567891" maxlength="11" pattern="[0-9]{11}" autocomplete="off"><div class="field-error" id="FE_regNin"></div></div>'+
            '<div class="consent-box">'+
                '<input type="checkbox" id="regNinConsent">'+
                '<label for="regNinConsent">I authorize PayGuard to verify my NIN with NIMC to retrieve my name and photograph for identity verification.</label>'+
            '</div>'+
            '<p id="regConsentHint" style="display:none;color:var(--text-muted);font-size:12px;margin:8px 0 0">Tick the box above to authorize NIN verification and continue</p>'+
            '<button type="submit" class="btn btn-primary btn-full btn-lg" id="registerBtn">Continue</button>'+
        '</form>'+
        '<p id="loginError" style="display:none;color:var(--danger);font-size:13px;margin-top:12px"></p>';
    // The Continue button stays disabled until the user agrees to NIN authorization —
    // mirroring the mobile register screen. Styling comes from .btn:disabled (opacity +
    // cursor). The submit handler still validates as defense.
    (function gateRegisterButton() {
        const consentBox = $('regNinConsent'), btn = $('registerBtn'), hint = $('regConsentHint');
        if (!consentBox || !btn || !hint) return;
        function sync() {
            const agreed = consentBox.checked;
            btn.disabled = !agreed;
            if (hint) hint.style.display = agreed ? 'none' : 'block';
        }
        consentBox.addEventListener('change', sync);
        sync();
    })();

    $('registerForm').addEventListener('submit', async e => {
        e.preventDefault();
        const btn = $('registerBtn'), err = $('loginError');
        const nin = $('regNin')?.value?.trim();
        if (!nin || !/^\d{11}$/.test(nin)) {
            err.textContent = 'NIN must be exactly 11 digits';
            err.style.display = 'block';
            return;
        }
        if (!$('regNinConsent')?.checked) {
            err.textContent = 'You must consent to NIN verification to create an account';
            err.style.display = 'block';
            return;
        }
        btn.disabled = true; btn.innerHTML = '<span class="spinner-sm"></span> Verifying NIN...';
        err.style.display = 'none';
        clearFieldErrors();
            const res = await apiPost('/auth/register', {
            nin: nin,
            deviceId: getDeviceId(),
            consentToNinVerification: true,
            contractVersion: currentContractVersion,
        });
        if (res && res.registrationToken) {
            regState.registrationToken = res.registrationToken;
            regState.ninFirstName = res.firstName || '';
            regState.ninLastName = res.lastName || '';
            regState.ninPhotoUrl = res.photoUrl || '';
            regState.ninLast4 = nin.slice(-4);
            regState.step = 2;
            saveRegProgress();
            // Show masked identity confirmation before proceeding
            showRegNinConfirm();
        } else {
            if (state.lastValidationErrors) {
                showFieldErrors(state.lastValidationErrors);
                err.textContent = 'Please correct the errors above.';
            } else {
                err.textContent = 'Registration failed. Check your NIN.';
            }
            err.style.display = 'block';
            btn.disabled = false; btn.textContent = 'Continue';
        }
    });
}

// Step 1b: Masked NIN identity confirmation (name keeps first 3 letters, photo blurred)
function showRegNinConfirm() {
    const firstName = regState.ninFirstName || '';
    const lastName = regState.ninLastName || '';
    const photoUrl = regState.ninPhotoUrl || '';
    const hasIdentity = firstName || lastName || photoUrl;

    $('loginFormContainer').innerHTML =
        '<div style="margin-bottom:16px">'+
            '<h3 style="margin:0 0 4px">Confirm Your Identity</h3>'+
            '<p style="color:var(--text-muted);font-size:12px;margin:0">We found a NIN record. Please confirm it is yours before continuing. For your privacy, names are partially masked and the photo is blurred.</p>'+
        '</div>'+
        (hasIdentity
            ? '<div class="nin-confirm">'+
                (photoUrl ? '<img class="nin-confirm-photo" src="'+esc(photoUrl)+'" alt="NIN photo (blurred)" onerror="this.style.display=\'none\'">' : '<div class="nin-confirm-photo" style="display:flex;align-items:center;justify-content:center;color:var(--text-dim);font-size:10px;filter:none">No photo</div>')+
                '<div class="nin-confirm-info">'+
                    '<div class="nin-masked-name">'+esc(maskNinName(firstName))+' '+esc(maskNinName(lastName))+'</div>'+
                    '<div class="nin-masked-sub">NIN ending '+esc(String(regState.ninLast4||''))+'</div>'+
                '</div>'+
            '</div>'
            : '')+
        '<div class="modal-actions" style="justify-content:space-between;margin-top:8px">'+
            '<button class="btn btn-outline" onclick="restartRegistration()">Not Me</button>'+
            '<button class="btn btn-primary" id="ninConfirmBtn" onclick="proceedAfterNinConfirm()">Yes, Continue</button></div>'+
        '<p id="loginError" style="display:none;color:var(--danger);font-size:13px;margin-top:12px"></p>';
}

// Masks a name keeping the first 3 letters (e.g. Adebayo → Ade••••)
function maskNinName(name) {
    if (!name) return '';
    if (name.length <= 3) return name + '***';
    return name.substring(0, 3) + '\u2022\u2022\u2022';
}

function proceedAfterNinConfirm() {
    toast('Identity confirmed! Now set your email.', 'success');
    showRegStep2();
}

// Step 2: Set email + OTP verification
function showRegStep2() {
    $('loginFormContainer').innerHTML =
        '<form id="regEmailForm">'+
            '<div style="margin-bottom:16px">'+
                '<h3 style="margin:0 0 4px">Step 2 of 6: Verify Email</h3>'+
                '<p style="color:var(--text-muted);font-size:12px;margin:0">Enter your email address. A verification code will be sent.</p>'+
            '</div>'+
            '<div class="form-group"><label>Email</label><input type="email" id="regEmail" required placeholder="you@example.com" autocomplete="email"><div class="field-error" id="FE_regEmail"></div></div>'+
            '<button type="submit" class="btn btn-primary btn-full btn-lg" id="regEmailBtn">Send Verification Code</button>'+
            '<div style="text-align:center;margin-top:8px"><button type="button" class="btn btn-ghost btn-sm" onclick="restartRegistration()" style="color:var(--text-dim);font-size:12px">Start over</button></div>'+
        '</form>'+
        '<p id="regEmailError" style="display:none;color:var(--danger);font-size:13px;margin-top:12px"></p>';

    $('regEmailForm').addEventListener('submit', async e => {
        e.preventDefault();
        const btn = $('regEmailBtn'), err = $('regEmailError');
        const email = $('regEmail')?.value?.trim();
        if (!email || !email.includes('@')) {
            err.textContent = 'Enter a valid email address';
            err.style.display = 'block';
            return;
        }
        btn.disabled = true; btn.innerHTML = '<span class="spinner-sm"></span> Sending OTP...';
        err.style.display = 'none';
        clearFieldErrors();
        const res = await apiPost('/auth/set-email', {
            registrationToken: regState.registrationToken,
            email: email,
        });
        if (res) {
            regState.email = email;
            regState.step = 3;
            saveRegProgress();
            toast('Verification code sent to your email!', 'success');
            showRegStep3();
        } else {
            if (state.lastValidationErrors) {
                showFieldErrors(state.lastValidationErrors);
                err.textContent = 'Please correct the errors above.';
            } else {
                // Token likely expired (60 min TTL) — clear saved progress so user can restart
                clearRegProgress();
                err.textContent = 'Session expired. Please start registration again.';
            }
            err.style.display = 'block';
            btn.disabled = false; btn.textContent = 'Send Verification Code';
        }
    });
}

// Step 3: Email OTP verification
function showRegStep3() {
    $('loginFormContainer').innerHTML =
        '<form id="regOtpForm">'+
            '<div style="margin-bottom:16px">'+
                '<h3 style="margin:0 0 4px">Step 3 of 6: Verify Email Code</h3>'+
                '<p style="color:var(--text-muted);font-size:12px;margin:0">Enter the 6-digit code sent to <strong>'+(regState.email||'your email')+'</strong>.</p>'+
            '</div>'+
            '<div class="form-group"><label>Verification Code</label><input type="text" id="regOtp" placeholder="000000" maxlength="6" pattern="[0-9]{6}" autocomplete="one-time-code"><div class="field-error" id="FE_regOtp"></div></div>'+
            '<button type="submit" class="btn btn-primary btn-full btn-lg" id="regOtpBtn">Verify Email</button>'+
            '<div style="text-align:center;margin-top:8px"><button type="button" class="btn btn-ghost btn-sm" onclick="showRegStep2()" style="color:var(--accent);font-size:12px">&#8592; Change email</button></div>'+
            '<div style="text-align:center;margin-top:4px"><button type="button" class="btn btn-ghost btn-sm" onclick="restartRegistration()" style="color:var(--text-dim);font-size:12px">Start over</button></div>'+
        '</form>'+
        '<p id="regOtpError" style="display:none;color:var(--danger);font-size:13px;margin-top:12px"></p>';

    $('regOtpForm').addEventListener('submit', async e => {
        e.preventDefault();
        const btn = $('regOtpBtn'), err = $('regOtpError');
        const otp = $('regOtp')?.value?.trim();
        if (!otp || !/^\d{6}$/.test(otp)) {
            err.textContent = 'Enter a valid 6-digit code';
            err.style.display = 'block';
            return;
        }
        btn.disabled = true; btn.innerHTML = '<span class="spinner-sm"></span> Verifying...';
        err.style.display = 'none';
        clearFieldErrors();
        const res = await apiPost('/auth/verify-email', {
            email: regState.email,
            otp: otp,
        });
        if (res) {
            regState.step = 4;
            saveRegProgress();
            toast('Email verified! Now verify your phone.', 'success');
            showRegStep4();
        } else {
            if (state.lastValidationErrors) {
                showFieldErrors(state.lastValidationErrors);
                err.textContent = 'Please correct the errors above.';
            } else {
                err.textContent = 'Invalid or expired code. Try again.';
            }
            err.style.display = 'block';
            btn.disabled = false; btn.textContent = 'Verify Email';
        }
    });
}

// Step 4: Set phone number + voice OTP
function showRegStep4() {
    $('loginFormContainer').innerHTML =
        '<form id="regPhoneForm">'+
            '<div style="margin-bottom:16px">'+
                '<h3 style="margin:0 0 4px">Step 4 of 6: Verify Phone</h3>'+
                '<p style="color:var(--text-muted);font-size:12px;margin:0">Enter your phone number. A voice call will deliver your verification code.</p>'+
            '</div>'+
            '<div class="form-group"><label>Phone Number</label><input type="tel" id="regPhone" required placeholder="+2348012345678" autocomplete="tel"><div class="field-error" id="FE_regPhone"></div></div>'+
            '<div style="font-size:11px;color:var(--text-dim);margin-top:-12px;margin-bottom:16px">Include country code (e.g., +234 for Nigeria)</div>'+
            '<button type="submit" class="btn btn-primary btn-full btn-lg" id="regPhoneBtn">Send Voice OTP</button>'+
            '<div style="text-align:center;margin-top:8px"><button type="button" class="btn btn-ghost btn-sm" onclick="restartRegistration()" style="color:var(--text-dim);font-size:12px">Start over</button></div>'+
        '</form>'+
        '<p id="regPhoneError" style="display:none;color:var(--danger);font-size:13px;margin-top:12px"></p>';

    $('regPhoneForm').addEventListener('submit', async e => {
        e.preventDefault();
        const btn = $('regPhoneBtn'), err = $('regPhoneError');
        const phone = $('regPhone')?.value?.trim();
        if (!phone || phone.length < 7) {
            err.textContent = 'Enter a valid phone number with country code';
            err.style.display = 'block';
            return;
        }
        btn.disabled = true; btn.innerHTML = '<span class="spinner-sm"></span> Sending voice OTP...';
        err.style.display = 'none';
        clearFieldErrors();
        const res = await apiPost('/auth/set-phone', {
            registrationToken: regState.registrationToken,
            phone: phone,
        });
        if (res) {
            regState.phone = phone;
            regState.step = 5;
            saveRegProgress();
            toast('A voice OTP has been sent to your phone!', 'success');
            showRegStep5();
        } else {
            if (state.lastValidationErrors) {
                showFieldErrors(state.lastValidationErrors);
                err.textContent = 'Please correct the errors above.';
            } else {
                clearRegProgress();
                err.textContent = 'Session expired. Please start registration again.';
            }
            err.style.display = 'block';
            btn.disabled = false; btn.textContent = 'Send Voice OTP';
        }
    });
}

// Step 5: Phone OTP verification
function showRegStep5() {
    $('loginFormContainer').innerHTML =
        '<form id="regPhoneOtpForm">'+
            '<div style="margin-bottom:16px">'+
                '<h3 style="margin:0 0 4px">Step 5 of 6: Verify Phone Code</h3>'+
                '<p style="color:var(--text-muted);font-size:12px;margin:0">Enter the 6-digit code delivered via voice call to <strong>'+(regState.phone||'your phone')+'</strong>.</p>'+
            '</div>'+
            '<div class="form-group"><label>Verification Code</label><input type="text" id="regPhoneOtp" placeholder="000000" maxlength="6" pattern="[0-9]{6}" autocomplete="one-time-code"><div class="field-error" id="FE_regPhoneOtp"></div></div>'+
            '<button type="submit" class="btn btn-primary btn-full btn-lg" id="regPhoneOtpBtn">Verify Phone</button>'+
            '<div style="text-align:center;margin-top:8px"><button type="button" class="btn btn-ghost btn-sm" onclick="showRegStep4()" style="color:var(--accent);font-size:12px">&#8592; Change phone number</button></div>'+
            '<div style="text-align:center;margin-top:4px"><button type="button" class="btn btn-ghost btn-sm" onclick="restartRegistration()" style="color:var(--text-dim);font-size:12px">Start over</button></div>'+
        '</form>'+
        '<p id="regPhoneOtpError" style="display:none;color:var(--danger);font-size:13px;margin-top:12px"></p>';

    $('regPhoneOtpForm').addEventListener('submit', async e => {
        e.preventDefault();
        const btn = $('regPhoneOtpBtn'), err = $('regPhoneOtpError');
        const otp = $('regPhoneOtp')?.value?.trim();
        if (!otp || !/^\d{6}$/.test(otp)) {
            err.textContent = 'Enter a valid 6-digit code';
            err.style.display = 'block';
            return;
        }
        btn.disabled = true; btn.innerHTML = '<span class="spinner-sm"></span> Verifying phone...';
        err.style.display = 'none';
        clearFieldErrors();
        const res = await apiPost('/auth/verify-phone', {
            phone: regState.phone,
            otp: otp,
        });
        if (res) {
            regState.step = 6;
            saveRegProgress();
            toast('Phone verified! Now set up your credentials.', 'success');
            showRegStep6();
        } else {
            if (state.lastValidationErrors) {
                showFieldErrors(state.lastValidationErrors);
                err.textContent = 'Please correct the errors above.';
            } else {
                err.textContent = 'Invalid or expired code. Try again.';
            }
            err.style.display = 'block';
            btn.disabled = false; btn.textContent = 'Verify Phone';
        }
    });
}

// Step 6: Username + Password setup
function showRegStep6() {
    $('loginFormContainer').innerHTML =
        '<form id="regFinalForm">'+
            '<div style="margin-bottom:16px">'+
                '<h3 style="margin:0 0 4px">Step 6 of 6: Set Credentials</h3>'+
                '<p style="color:var(--text-muted);font-size:12px;margin:0">Choose a username and password to complete your account setup.</p>'+
            '</div>'+
            '<div class="form-group"><label>Username</label><input type="text" id="regUsername" placeholder="johndoe (3-20 chars, lowercase)" minlength="3" maxlength="20" pattern="[a-z0-9_-]{3,20}" autocomplete="username"><div class="field-error" id="FE_regUsername"></div></div>'+
            '<div class="form-group"><label>Password</label><div class="pw-wrapper"><input type="password" id="regPassword" required placeholder="Min. 12 characters, uppercase, lowercase, digit, special char" minlength="12" autocomplete="new-password"><button type="button" class="pw-toggle" onclick="togglePwReveal(\'regPassword\', this)" tabindex="-1" aria-label="Toggle password visibility">&#128065;</button></div><div class="field-error" id="FE_regPassword"></div></div>'+
            '<div id="regPwCriteria" style="font-size:11px;color:var(--text-muted);margin:-8px 0 16px;padding:0">'+
                '<div id="pwC1">&#9679; At least 12 characters</div>'+
                '<div id="pwC2">&#9679; Uppercase letter (A-Z)</div>'+
                '<div id="pwC3">&#9679; Lowercase letter (a-z)</div>'+
                '<div id="pwC4">&#9679; Digit (0-9)</div>'+
                '<div id="pwC5">&#9679; Special character (!@#$%^&amp;*)</div>'+
            '</div>'+
            '<button type="submit" class="btn btn-primary btn-full btn-lg" id="regFinalBtn">Complete Registration</button>'+
            '<div style="text-align:center;margin-top:8px"><button type="button" class="btn btn-ghost btn-sm" onclick="restartRegistration()" style="color:var(--text-dim);font-size:12px">Start over</button></div>'+
        '</form>'+
        '<p id="regFinalError" style="display:none;color:var(--danger);font-size:13px;margin-top:12px"></p>';

    // Add real-time password criteria checking
    const pwInput = $('regPassword');
    if (pwInput) {
        pwInput.addEventListener('input', function() {
            const v = this.value;
            setPwCriterion('pwC1', v.length >= 12);
            setPwCriterion('pwC2', /[A-Z]/.test(v));
            setPwCriterion('pwC3', /[a-z]/.test(v));
            setPwCriterion('pwC4', /\d/.test(v));
            setPwCriterion('pwC5', /[^a-zA-Z0-9]/.test(v));
        });
    }

    $('regFinalForm').addEventListener('submit', async e => {
        e.preventDefault();
        const btn = $('regFinalBtn'), err = $('regFinalError');
        const username = $('regUsername')?.value?.trim();
        const password = $('regPassword')?.value;
        if (!username || username.length < 3) {
            err.textContent = 'Username must be at least 3 characters';
            err.style.display = 'block';
            return;
        }
        if (!password || password.length < 12) {
            err.textContent = 'Password must be at least 12 characters with uppercase, lowercase, digit, and special character';
            err.style.display = 'block';
            return;
        }
        btn.disabled = true; btn.innerHTML = '<span class="spinner-sm"></span> Completing registration...';
        err.style.display = 'none';
        clearFieldErrors();
        const res = await apiPost('/auth/setup-credentials', {
            registrationToken: regState.registrationToken,
            username: username,
            password: password,
        });
        if (res) {
            state.token = res.accessToken;
            state.refreshToken = res.refreshToken;
            state.activeRole = 'Buyer';
            localStorage.setItem('pg_test_token', res.accessToken);
            localStorage.setItem('pg_test_refresh', res.refreshToken);
            localStorage.setItem('pg_test_role', state.activeRole);
            regState = {};
            clearRegProgress();
            toast('Welcome to PayGuard!', 'success');
            verifyAndLoad();
        } else {
            if (state.lastValidationErrors) {
                showFieldErrors(state.lastValidationErrors);
                err.textContent = 'Please correct the errors above.';
            } else {
                err.textContent = 'Registration failed. Check your details.';
            }
            err.style.display = 'block';
            btn.disabled = false; btn.textContent = 'Complete Registration';
        }
    });
}

// ── Password Criterion Helper ───────────────────────────────────
function setPwCriterion(id, met) {
    const el = document.getElementById(id);
    if (!el) return;
    if (!el.dataset.original) {
        el.dataset.original = el.textContent.replace(/^[^a-zA-Z]+\s*/, '').trim();
    }
    el.style.color = met ? 'var(--success, #00c853)' : 'var(--text-muted)';
    el.innerHTML = (met ? '&#10003; ' : '&#9679; ') + el.dataset.original;
}

async function renderApp() {
    state.view = 'dashboard';
    renderSidebar();
    loadDashboard();
}

//  Verify Email (from profile/modal)
function showVerifyEmail() {
    closeModal();
    openModal(400,
        '<h3>Verify Email</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Enter the OTP sent to your email.</p>'+
        '<div class="form-group"><label>OTP Code</label><input type="text" id="veOtp" required placeholder="000000" maxlength="6"></div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-primary" onclick="verifyEmail()">Verify</button></div>'
    );
}
async function verifyEmail() {
    const otp = $('veOtp')?.value?.trim();
    if (!otp) { toast('Enter the OTP code', 'warning'); return; }
    const res = await apiPost('/auth/verify-email', { email: state.user?.email, otp });
    if (res) { toast('Email verified!', 'success'); closeModal(); state.user.emailVerified = true; refreshView(); }
}

Object.assign(window, {
    renderLogin, showLoginForm, showRegisterForm, renderApp,
    showVerifyEmail, verifyEmail,
    togglePwReveal,
    showRegNinConfirm, proceedAfterNinConfirm, maskNinName,
});

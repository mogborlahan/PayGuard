/* 
   JS  PayGuard Test App  Profile Page
    */

// Profile as a full page view, not a modal (Requirement #2)
function showProfilePage() {
    state.view = 'profile';
    renderSidebar();
    loadProfilePage();
}

async function loadProfilePage() {
    renderLoading();
    const main = $('mainContent');
    const u = state.user;
    const p = state.profile;

    // §EscrowId disclosure: Escrow IDs are only displayed once verification is complete
    // (BVN verified + payout bank account). Backend withholds them in the profile payload
    // until then; this client-side check prevents stale cached IDs from showing.
    // A backend-returned escrowId is authoritative (backend only returns it when verified),
    // so we treat its presence as verified even if kycStatus hasn't loaded yet.
    const kycStatusStr = u.kycStatus || p?.kycStatus;
    // A backend-returned escrowId is authoritative only when the status hasn't loaded
    // yet (fresh login before profile/kyc fetch). If any known non-verified status is
    // present (Incomplete/NotSubmitted/Pending/Rejected), don't show stale cached IDs.
    const kycVerified = kycStatusStr === 'Verified'
        || (!kycStatusStr && (!!u.escrowId || !!u.buyerEscrowId));
    const hasEscrow = kycVerified && !!u.escrowId;
    const hasBuyerEscrow = kycVerified && !!u.buyerEscrowId;
    const formattedSellerEscrow = hasEscrow ? u.escrowId.replace(/^(.{4})(.{4})(.)$/, '$1-$2-$3') : '-';
    const formattedBuyerEscrow = hasBuyerEscrow ? u.buyerEscrowId.replace(/^(.{4})(.{4})(.)$/, '$1-$2-$3') : '-';

    // §Contact/Support: rendered with defaults immediately (non-blocking),
    // then updated async with values from the backend (Support:Email / Support:Url config)
    const support = getSupportInfoSync();

    var activeRole = state.activeRole || 'Buyer';
    var isBuyerView = activeRole === 'Buyer';
    var displayId = isBuyerView ? formattedBuyerEscrow : formattedSellerEscrow;
    var displayLabel = isBuyerView ? 'Buyer EscrowID' : 'Seller EscrowID';
    var hasDisplayEscrow = isBuyerView ? hasBuyerEscrow : hasEscrow;

    const escrowSectionHtml = hasDisplayEscrow
        ? '<div style="display:flex;flex-direction:column;gap:12px">'+
            '<div style="display:flex;align-items:center;justify-content:space-between">'+
                '<div><div style="font-size:11px;font-weight:600;color:var(--text-muted)">'+esc(displayLabel)+'</div>'+
                '<div style="font-size:18px;font-weight:700;font-family:monospace;letter-spacing:2px">'+esc(displayId)+'</div></div>'+
                '<div class="btn-group"><button class="btn btn-sm btn-primary" onclick="copyEscrowId(\''+esc(displayId)+'\')"> Copy</button>'+
                (isBuyerView ? '<button class="btn btn-sm btn-outline" onclick="rotateEscrowId()" style="color:var(--warning)"> Rotate</button>' : '')+'</div></div>'+
            '<div style="font-size:11px;color:var(--text-muted);margin-top:4px">'+
                (isBuyerView
                    ? 'Your Buyer Escrow ID can be rotated if compromised. Share it for payment link lookups.'
                    : 'Share your Seller Escrow ID for payment link lookups.')+
            '</div></div>'
        : '<div style="text-align:center;padding:8px">'+
            '<div style="font-size:13px;color:var(--text-muted)">No Escrow ID assigned yet</div>'+
            '<div style="font-size:11px;color:var(--text-dim);margin-top:4px">Complete KYC verification to receive your Escrow ID</div>'+
          '</div>';

    main.innerHTML =
    '<div class="profile-page">'+
        '<div class="section-header"><h2> Profile</h2><div class="actions"><button class="btn btn-sm btn-outline" onclick="loadProfilePage()">'+iconSvg('refresh')+' Refresh</button></div></div>'+
        (kycVerified ? '' : '<div class="card" style="padding:12px 16px;margin-bottom:12px;display:flex;gap:10px;align-items:center">'+
            '<span style="font-size:16px">&#128274;</span>'+
            '<div style="font-size:12px;color:var(--text-muted)"><strong>Escrow IDs locked</strong> — complete KYC verification (BVN + bank account) to receive your Escrow IDs.</div></div>')+

        '<div class="card">'+
            '<div class="profile-header" style="display:flex;align-items:center;gap:50px;padding:20px 24px">'+
                '<div class="profile-avatar" style="flex-shrink:0;width:64px;height:64px;border-radius:32px;background:var(--accent);color:#fff;display:flex;align-items:center;justify-content:center;font-size:24px;font-weight:800">'+getInitials()+'</div>'+
                '<div>'+
                    '<h2 style="font-size:22px;font-weight:700;margin:0">'+esc(((u.firstName||'')+' '+(u.lastName||'')).trim() || u.email || 'User')+'</h2>'+
                    '<div style="color:var(--text-muted);font-size:13px;margin-top:2px">@'+esc(u.username||'no-username')+'</div>'+
                    '<div style="margin-top:6px">'+statusBadge(state.activeRole)+'</div>'+
                '</div>'+
            '</div>'+

            '<div class="profile-section">'+
                '<div class="modal-section-title">Account Details</div>'+
                '<div class="detail-grid">'+
                    '<div class="detail-item"><span class="detail-label">Email</span><span class="detail-value">'+esc(u.email)+' '+(u.emailVerified?'':'<button class="btn btn-sm btn-primary" style="font-size:10px;padding:2px 6px" onclick="showVerifyEmail()">Verify</button>')+'</span></div>'+
                    '<div class="detail-item"><span class="detail-label">Phone</span><span class="detail-value">'+esc(p?.phoneNumber||'-')+' '+(u.phoneVerified?'':'')+'</span></div>'+
                    '<div class="detail-item"><span class="detail-label">Username</span><span class="detail-value">@'+esc(u.username||'Not set')+'</span></div>'+                    '<div class="detail-item"><span class="detail-label">Trust Score</span><span class="detail-value"><span class="badge badge-'+(u.trustScore>=75?'green':u.trustScore>=55?'teal':u.trustScore>=30?'yellow':'red')+'">'+esc(u.trustScore>=75?'Strong':u.trustScore>=55?'Good':u.trustScore>=30?'Fair':'Developing')+'</span></span></div>' +
                    '<div class="detail-item"><span class="detail-label">KYC Status</span><span class="detail-value">'+statusBadge(u.kycStatus)+'</span></div>'+
                    '<div class="detail-item"><span class="detail-label">Member Since</span><span class="detail-value">'+formatDate(u.createdAt)+'</span></div>'+
                '</div>'+
            '</div>'+

            // Escrow ID section (shows seller + buyer IDs)
            '<div class="profile-section">'+
                '<div class="modal-section-title">Escrow IDs</div>'+
                '<div style="padding:12px;background:var(--bg);border:1px solid var(--border);border-radius:var(--radius)">'+
                    escrowSectionHtml+
                '</div>'+
            '</div>'+

            '<div style="text-align:center;margin-top:20px;padding:16px 0">'+
                '<button class="btn btn-primary" style="padding:12px 32px;font-size:15px" onclick="showChangePassword()"> Change Password</button>'+
            '</div>'+
        '</div>'+

        // Contact & Support card (mirrors the mobile About screen)
        '<div class="card" style="margin-top:16px">'+
            '<div class="modal-section-title">Contact & Support</div>'+
            '<div style="padding:4px 0">'+
                '<a id="supportMailLink" href="mailto:'+esc(support.email)+'" style="display:flex;align-items:center;justify-content:space-between;padding:14px 16px;text-decoration:none;color:inherit;border-bottom:1px solid var(--border)">'+
                    '<span id="supportMailText" style="font-size:14px;font-weight:500;color:var(--text)">'+esc(support.email)+'</span>'+
                    '<span style="color:var(--text-muted)">'+iconSvg('send')+'</span></a>'+
                '<a id="supportUrlLink" href="'+esc(support.url)+'" target="_blank" rel="noopener" style="display:flex;align-items:center;justify-content:space-between;padding:14px 16px;text-decoration:none;color:inherit">'+
                    '<span style="font-size:14px;font-weight:500;color:var(--text)">Support Center</span>'+
                    '<span style="color:var(--text-muted)">'+iconSvg('send')+'</span></a>'+
            '</div>'+
        '</div>'+
    '</div>';

    // Fire the support-info fetch without blocking the render
    getSupportInfo().then(updateSupportCard);
}

// Support contact info — fetched once from the public /support endpoint
// (falls back to defaults if the request fails or the endpoint is unavailable)
let supportInfoCache = null;
const SUPPORT_DEFAULTS = { email: 'support@payguard.com', url: 'https://payguard.io/support' };

function getSupportInfoSync() {
    return supportInfoCache || SUPPORT_DEFAULTS;
}

async function getSupportInfo() {
    if (supportInfoCache) return supportInfoCache;
    const res = await apiGet('/support', { silent: true });
    supportInfoCache = res || SUPPORT_DEFAULTS;
    return supportInfoCache;
}

// Updates the rendered Contact & Support card with fetched values (if present)
function updateSupportCard(support) {
    if (!support) return;
    const mailLink = $('supportMailLink');
    const mailText = $('supportMailText');
    const urlLink = $('supportUrlLink');
    if (mailLink && support.email) mailLink.href = 'mailto:' + support.email;
    if (mailText && support.email) mailText.textContent = support.email;
    if (urlLink && support.url) urlLink.href = support.url;
}

function copyEscrowId(text) {
    navigator.clipboard.writeText(text).then(() => toast('Escrow ID copied!', 'success')).catch(() => {
        const ta = document.createElement('textarea');
        ta.value = text; ta.style.position='fixed'; ta.style.opacity='0';
        document.body.appendChild(ta); ta.select(); document.execCommand('copy'); document.body.removeChild(ta);
        toast('Escrow ID copied!', 'success');
    });
}

async function rotateEscrowId() {
    if (!confirm('Are you sure you want to rotate your Escrow IDs? This will generate new IDs and the old ones will stop working.')) return;
    const res = await apiPost('/kyc/rotate-escrow-id');
    if (res) {
        toast('Escrow IDs rotated!', 'success');
        // Refresh profile to get new IDs
        state.profile = await apiGet('/auth/profile');
        if (state.profile) {
            if (state.profile.escrowId) state.user.escrowId = state.profile.escrowId;
            if (state.profile.buyerEscrowId) state.user.buyerEscrowId = state.profile.buyerEscrowId;
        }
        loadProfilePage();
    }
}

//  Change Password 
function showChangePassword() {
    clearFieldErrors();
    openModal(440,
        '<h3> Change Password</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Password must contain: at least 8 characters, 1 uppercase, 1 lowercase, 1 digit, and 1 special character.</p>'+
        '<div class="form-group"><label>Current Password</label><input type="password" id="cpCurrent" required placeholder="Enter current password" autocomplete="current-password"><div class="field-error" id="FE_cpCurrent"></div></div>'+
        '<div class="form-group"><label>New Password (min. 8 characters)</label><input type="password" id="cpNew" required placeholder="Enter new password" minlength="8" autocomplete="new-password"><div class="field-error" id="FE_cpNew"></div></div>'+
        '<div class="form-group"><label>Confirm New Password</label><input type="password" id="cpConfirm" required placeholder="Confirm new password"><div class="field-error" id="FE_cpConfirm"></div></div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-primary" onclick="changePassword()"> Change Password</button></div>'
    );
}

async function changePassword() {
    clearFieldErrors();
    const currentPassword = $('cpCurrent')?.value?.trim();
    const newPassword = $('cpNew')?.value?.trim();
    const confirmPassword = $('cpConfirm')?.value?.trim();

    if (!currentPassword) { toast('Current password is required', 'warning'); return; }
    if (!newPassword || newPassword.length < 8) { toast('New password must be at least 8 characters', 'warning'); return; }
    if (newPassword !== confirmPassword) { toast('Passwords do not match', 'warning'); return; }

    // Change-password is step-up protected ([RequireStepUp(ActionType = "change_password")] → 401
    // without a valid step-up). The current password doubles as the step-up credential, and
    // skipLogoutOn401 keeps a failed attempt from looking like a session expiry.
    const res = await apiPost('/auth/change-password', { currentPassword, newPassword }, {
        headers: { 'X-Step-Up-Password': currentPassword },
        skipLogoutOn401: true,
    });
    if (res) {
        toast('Password changed successfully!', 'success');
        closeModal();
    } else if (state.lastValidationErrors) {
        showFieldErrors(state.lastValidationErrors);
    }
}

// Device registration removed per requirement — app users should not register device tokens.
// See notifications preferences in notifications.js for notification channel management.

//  Logout All Devices — session management, not device registration
async function logoutAllDevices() {
    if (!confirm('Are you sure? This will sign you out from ALL devices and sessions.')) return;
    const res = await apiPost('/auth/logout-all');
    if (res) {
        toast('Logged out from all devices.', 'success');
        logout();
    }
}

//  Step-Up Authentication 
function showStepUpAuth() {
    closeModal();
    openModal(420,
        '<h3> Step-Up Authentication</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Initiate step-up auth to verify your identity.</p>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-primary" onclick="initiateStepUp()"> Initiate Step-Up</button></div>'
    );
}

async function initiateStepUp() {
    const res = await apiPost('/auth/step-up/initiate');
    if (res) {
        toast('Verification code sent to your email and phone.', 'success');
        showStepUpVerify();
    }
}

function showStepUpVerify() {
    closeModal();
    clearFieldErrors();
    openModal(400,
        '<h3> Verify Step-Up Code</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Enter the 6-digit verification code that was sent.</p>'+
        '<div class="form-group"><label>OTP Code (6-digit)</label><input type="text" id="suOtp" required placeholder="000000" maxlength="6"><div class="field-error" id="FE_suOtp"></div></div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-primary" onclick="submitStepUpOtp()"> Verify Code</button></div>'
    );
}

async function submitStepUpOtp() {
    clearFieldErrors();
    const otp = $('suOtp')?.value?.trim();
    if (!otp || otp.length !== 6) { toast('Enter a 6-digit verification code', 'warning'); return; }
    const res = await apiPost('/auth/step-up/verify', { otp });
    if (res) {
        toast('Step-up verified! Token: '+res.stepUpToken, 'success');
        closeModal();
    } else if (state.lastValidationErrors) {
        showFieldErrors(state.lastValidationErrors);
    }
}

Object.assign(window, {
    showProfilePage, loadProfilePage, copyEscrowId, rotateEscrowId, getSupportInfo, updateSupportCard,
    showChangePassword, changePassword,
    showStepUpAuth, initiateStepUp, showStepUpVerify, submitStepUpOtp,
    logoutAllDevices,
});

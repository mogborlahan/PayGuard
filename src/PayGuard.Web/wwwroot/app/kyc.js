/* 
   JS  PayGuard Test App  KYC
   Simplified: registration auto-verifies NIN, face/liveness, email, phone.
   Only remaining KYC steps: BVN verification + Bank Account setup.
   Buyers and sellers see the same view until KYB threshold is crossed.

   DESIGN: loadKyc() renders immediately from state.user profile data so the
   page never hangs. API calls fire in the background to enrich the view
   when/if they respond. If APIs timeout or fail, the basic view persists.
    */

async function loadKyc() {
    const main = $('mainContent');
    if (!main) return;
    
    // Phase 1: render immediately from profile (no API dependency)
    renderKycFromProfile(main);
    
    // Phase 2: try to enrich with API data in background
    var apiData = await Promise.all([
        apiGet('/kyc/status').catch(function() { return null; }),
        apiGet('/kyc/verification-status').catch(function() { return null; }),
    ]);
    
    // Only update if we got actual data back
    var status = apiData[0];
    var verStatus = apiData[1];
    if (status || verStatus) {
        // Update state.user with escrow IDs from verification-status if available
        if (verStatus && state.user) {
            if (verStatus.escrowId) state.user.escrowId = verStatus.escrowId;
            if (verStatus.credentialVersion != null) state.user.credentialVersion = verStatus.credentialVersion;
        }
        renderKycFromProfile(main, status, verStatus);
    }
}

function renderKycFromProfile(main, apiStatus, apiVerStatus) {
    var user = state.user || {};
    var kycStatus = apiStatus?.status || user.kycStatus || 'Incomplete';
    // Map backend 'NotSubmitted' to 'Incomplete' for display when partial progress exists
    if (kycStatus === 'NotSubmitted' && (apiVerStatus?.bvnVerified || apiVerStatus?.bankName)) {
        kycStatus = 'Incomplete';
    }
    if (state.user) state.user.kycStatus = kycStatus;
    
    var vs = apiVerStatus || {};
    var buyerScore = vs.buyerTrustScore || vs.trustScore || user.trustScore || 0;
    // Buyer trust score is 0-40 scale from KYC score calculator; map to tier labels
    var buyerTier = buyerScore >= 36 ? 'Strong' : buyerScore >= 28 ? 'Good' : buyerScore >= 15 ? 'Fair' : 'Developing';
    var buyerTierColor = buyerScore >= 36 ? 'green' : buyerScore >= 28 ? 'teal' : buyerScore >= 15 ? 'yellow' : 'red';
    
    var userRoles = user.roles || [];
    var isSeller = Array.isArray(userRoles) && userRoles.some(function(r) {
        return String(r).toLowerCase() === 'seller';
    });
    var bankAdded = !!(vs.bankName && vs.bankAccountNumber);
    
    var bvnVerified = vs.bvnVerified ?? null;
    var bankName = vs.bankName || null;
    var bankAccountNum = vs.bankAccountNumber || null;
    var bankAccountName = vs.bankAccountName || null;
    var bvnVerificationRef = vs.bvnVerificationRef || null;

    main.innerHTML =
    '<div class="section-header"><h2>KYC Verification</h2>'+
        '<div class="subtitle">Complete your verification to unlock platform features</div>'+
        '<div class="actions"><button class="btn btn-sm btn-outline" onclick="loadKyc()">'+iconSvg('refresh')+' Refresh</button></div></div>'+

    // Status banner
    '<div class="card" style="padding:16px;display:flex;align-items:center;justify-content:space-between">'+
        '<div><div style="font-weight:600;font-size:15px">Status: '+statusBadge(kycStatus)+'</div>'+
        '<div style="font-size:12px;color:var(--text-muted);margin-top:2px">'+
            (kycStatus==='Verified'?'All verifications complete':
             kycStatus==='Pending'?'Documents under review — check back later':
             kycStatus==='Rejected'?'Some verifications were rejected. Please resubmit.':
             'Complete verification to unlock platform features')+
        '</div></div>'+
        '<div style="display:flex;align-items:center;gap:8px">'+
            '<span class="badge badge-'+buyerTierColor+'" style="font-size:13px;padding:4px 10px">'+esc(buyerTier)+'</span>'+
            '<div style="font-size:11px;color:var(--text-dim);line-height:1.2"><div>Trust</div><div>Standing</div></div>'+
        '</div>'+
    '</div>'+

    

    // BVN verification
    (bvnVerified === true
        ? '<div class="card"><div class="pl-preview" style="border-color:var(--success-bg);margin-bottom:4px">'+
            '<div style="text-align:center;min-width:44px"><div style="width:32px;height:32px;border-radius:50%;background:var(--success-bg);color:var(--success);display:flex;align-items:center;justify-content:center;font-size:16px;margin:0 auto 2px">&#10003;</div>'+
            '<div style="font-size:9px;font-weight:600;color:var(--success)\">Done</div></div>'+
            '<div class="pl-preview-info"><div class="pl-title">BVN Verified</div>'+
            '<div class="pl-desc" style="font-size:11px">Ref: '+(bvnVerificationRef||'-')+'</div></div></div></div>'
        : bvnVerified === false
            ? '<div class="card" style="cursor:pointer" onclick="showBvnVerification()">'+
                '<div class="pl-preview" style="border-color:var(--warning-bg);margin-bottom:4px">'+
                '<div style="text-align:center;min-width:44px"><div style="width:32px;height:32px;border-radius:50%;background:var(--warning-bg);color:var(--warning);display:flex;align-items:center;justify-content:center;font-size:14px;margin:0 auto 2px">!</div>'+
                '<div style="font-size:9px;font-weight:600;color:var(--warning)\">Pending</div></div>'+
                '<div class="pl-preview-info"><div class="pl-title">Verify BVN</div>'+            '<div class="pl-desc" style="font-size:11px">Verify your BVN via Prembly (+10 pts) to enable bank account setup</div></div></div></div>'
        : // null = unknown (profile didn't have this data)
            '<div class="card" style="cursor:pointer" onclick="showBvnVerification()">'+
                '<div class="pl-preview" style="border-color:var(--info-bg);margin-bottom:4px">'+
                '<div style="text-align:center;min-width:44px"><div style="width:32px;height:32px;border-radius:50%;background:var(--info-bg);color:var(--accent);display:flex;align-items:center;justify-content:center;font-size:14px;margin:0 auto 2px">?</div>'+
                '<div style="font-size:9px;font-weight:600;color:var(--accent)\">Check</div></div>'+
                '<div class="pl-preview-info"><div class="pl-title">Verify BVN</div>'+
                '<div class="pl-desc" style="font-size:11px">Verify your BVN to enable bank account setup</div></div></div></div>'
    )+

    // Bank Account (only shown after BVN is verified)
    (bvnVerified
        ? (bankAdded
            ? '<div class="card"><div class="pl-preview" style="border-color:var(--success-bg);margin-bottom:4px">'+
                '<div style="text-align:center;min-width:44px"><div style="width:32px;height:32px;border-radius:50%;background:var(--success-bg);color:var(--success);display:flex;align-items:center;justify-content:center;font-size:16px;margin:0 auto 2px">&#10003;</div>'+
                '<div style="font-size:9px;font-weight:600;color:var(--success)\">Saved</div></div>'+
                '<div class="pl-preview-info"><div class="pl-title">'+esc(bankName||'Bank Account')+'</div>'+
                '<div class="pl-desc" style="font-size:11px">***'+esc((bankAccountNum||'').slice(-4))+
                (bankAccountName ? ' ('+esc(bankAccountName)+')' : '')+'</div></div></div></div>'
            : '<div class="card" style="cursor:pointer" onclick="showBankAccountForm()">'+
                '<div class="pl-preview" style="border-color:var(--warning-bg);margin-bottom:4px">'+
                '<div style="text-align:center;min-width:44px"><div style="width:32px;height:32px;border-radius:50%;background:var(--warning-bg);color:var(--warning);display:flex;align-items:center;justify-content:center;font-size:14px;margin:0 auto 2px">!</div>'+
                '<div style="font-size:9px;font-weight:600;color:var(--warning)\">Setup</div></div>'+
                '<div class="pl-preview-info"><div class="pl-title">Add Payout Bank Account</div>'+
                '<div class="pl-desc" style="font-size:11px">Add your bank account to receive payouts (+5 pts)</div></div></div></div>'
        )
        : '')+

    // Escrow ID is shown on the Profile page, not here
    '';
}

//  BVN Verification Modal 
function showBvnVerification() {
    clearFieldErrors();
    openModal(480,
        '<h3> Verify BVN</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Enter your 11-digit BVN to verify your bank account via Prembly. This adds +10 to your trust score and enables payout bank account setup.</p>'+
        '<div class="form-group"><label>BVN (11 digits)</label>'+
        '<input type="text" id="kycBvn" placeholder="22123456781" maxlength="11" pattern="[0-9]{11}"><div class="field-error" id="FE_kycBvn"></div></div>'+
        '<div class="form-group"><label>Selfie URL (optional — enables combined liveness check)</label>'+
        '<input type="text" id="kycBvnSelfie" placeholder="https://example.com/selfie.jpg"><div class="field-error" id="FE_kycBvnSelfie"></div>'+
        '<div style="font-size:11px;color:var(--text-dim);margin-top:-8px">Providing a selfie enables face match liveness in a single API call (faster)</div></div>'+
        '<div class="consent-box">'+
            '<input type="checkbox" id="kycBvnConsent" onchange="toggleKycConsent(\'kycBvnConsent\',\'kycBvnSubmitBtn\')">'+
            '<label for="kycBvnConsent">I authorize PayGuard to send my BVN to our identity partner to verify my identity and retrieve my name and bank details.</label>'+
        '</div>'+
        '<p id="kycBvnConsentHint" style="display:none;color:var(--text-muted);font-size:12px;margin:-8px 0 12px">Tick the box above to authorize BVN verification and continue</p>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-primary" id="kycBvnSubmitBtn" onclick="submitBvnVerification()"> Verify BVN</button></div>'
    );
    toggleKycConsent('kycBvnConsent', 'kycBvnSubmitBtn');
}

// Toggles a consent-gated modal button (disabled + hint) until the checkbox is ticked.
function toggleKycConsent(checkboxId, btnId) {
    const cb = $(checkboxId), btn = $(btnId);
    if (!cb || !btn) return;
    const agreed = cb.checked;
    btn.disabled = !agreed;
    btn.style.opacity = agreed ? '' : '0.5';
    const hint = $(checkboxId + 'Hint');
    if (hint) hint.style.display = agreed ? 'none' : 'block';
}

async function submitBvnVerification() {
    const bvn = $('kycBvn')?.value?.trim();
    if (!bvn || bvn.length !== 11) { toast('Enter a valid 11-digit BVN', 'warning'); return; }
    // Defensive: the button is disabled until consent, but never trust the DOM alone.
    if (!$('kycBvnConsent')?.checked) { toast('Tick the consent box to authorize BVN verification', 'warning'); return; }
    const selfie = $('kycBvnSelfie')?.value?.trim();
    clearFieldErrors();
    
    const endpoint = selfie ? '/kyc/verify-bvn-with-face' : '/kyc/verify-bvn';
    const body = selfie
        ? { bvnNumber: bvn, selfieUrl: selfie, consentToBvnVerification: true }
        : { bvnNumber: bvn, consentToBvnVerification: true };
    
    const res = await apiPost(endpoint, body);
    if (res) {
        const msg = res.optimized
            ? 'BVN+Face verified in one call! Trust score: '+res.trustScore+'/40'
            : 'BVN verified! Trust score: '+res.trustScore+'/40';
        toast(msg, 'success');
        closeModal();
        loadKyc();
    } else if (state.lastValidationErrors) {
        showFieldErrors(state.lastValidationErrors);
    }
}

//  Bank Account Setup Modal — searchable bank dropdown 
// Banks are filtered live as the user types; selecting one fills the field.
const PAYGUARD_BANKS = [
    'Access Bank', 'Citibank', 'Ecobank', 'Fidelity Bank', 'First Bank',
    'First City Monument Bank (FCMB)', 'Globus Bank', 'GTBank', 'Heritage Bank',
    'Jaiz Bank', 'Keystone Bank', 'Kuda Bank', 'Moniepoint', 'OPay',
    'Polaris Bank', 'Providus Bank', 'Stanbic IBTC Bank', 'Standard Chartered',
    'Sterling Bank', 'Suntrust Bank', 'Titan Trust Bank', 'Union Bank',
    'United Bank for Africa (UBA)', 'Unity Bank', 'VFD Microfinance Bank',
    'Wema Bank', 'Zenith Bank'
];

let kycSelectedBank = '';

function showBankAccountForm() {
    clearFieldErrors();
    kycSelectedBank = '';
    
    openModal(500,
        '<h3> Add Payout Bank Account</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Add your bank account to receive payouts. The name on this account MUST match your verified BVN/NIN name.</p>'+
        '<div class="form-group"><label>Bank Name *</label><div class="bank-search-wrap">'+
            '<input type="text" id="kycBankSearch" placeholder="Select or search your bank..." autocomplete="off" onclick="showBankList()" onfocus="showBankList()" oninput="filterBanks()">'+
            '<div class="bank-search-list" id="kycBankList"></div>'+
            '<input type="hidden" id="kycBank" value="">'+
            '<div class="field-error" id="FE_kycBank"></div></div></div>'+
        '<div class="form-group"><label>Account Number * (10 digits)</label>'+
        '<input type="text" id="kycAccountNum" placeholder="0123456789" maxlength="10" pattern="[0-9]{10}"><div class="field-error" id="FE_kycAccountNum"></div></div>'+
        '<div class="form-group"><label>Account Holder Name (optional — verified via Prembly)</label>'+
        '<input type="text" id="kycAccountName" placeholder="John Doe"><div class="field-error" id="FE_kycAccountName"></div></div>'+
        '<div class="consent-box">'+
            '<input type="checkbox" id="kycBankConsent" onchange="toggleKycConsent(\'kycBankConsent\',\'kycBankSubmitBtn\')">'+
            '<label for="kycBankConsent">I authorize PayGuard to verify and store my payout bank account details.</label>'+
        '</div>'+
        '<p id="kycBankConsentHint" style="display:none;color:var(--text-muted);font-size:12px;margin:-8px 0 12px">Tick the box above to authorize saving your bank account</p>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-primary" id="kycBankSubmitBtn" onclick="submitBankAccount()"> Save Account</button></div>'
    );
    toggleKycConsent('kycBankConsent', 'kycBankSubmitBtn');

    // Dropdown stays closed until the field is clicked/focused.
    // showBankList() opens it; filterBanks() live-filters while typing.
}

// Renders the filtered bank list; empty query shows all banks.
function renderBankList(query) {
    const list = $('kycBankList');
    if (!list) return;
    const q = (query || '').trim().toLowerCase();
    const filtered = q
        ? PAYGUARD_BANKS.filter(function(b) { return b.toLowerCase().indexOf(q) !== -1; })
        : PAYGUARD_BANKS;
    if (filtered.length === 0) {
        list.innerHTML = '<div class="bank-search-empty">Not found — no bank matches "'+esc(query)+'"</div>';
        return;
    }
    list.innerHTML = filtered.map(function(b) {
        return '<button type="button" class="bank-search-item'+(b === kycSelectedBank ? ' active' : '')+'" onclick="selectBank(\''+b.replace(/'/g, "\\'")+'\')">'+esc(b)+'</button>';
    }).join('');
}

// Opens the dropdown. Empty query → all banks; otherwise filtered by current input.
function showBankList() {
    const search = $('kycBankSearch');
    renderBankList(search ? search.value : '');
}

function filterBanks() {
    renderBankList($('kycBankSearch')?.value || '');
}

function selectBank(name) {
    kycSelectedBank = name;
    const search = $('kycBankSearch');
    const hidden = $('kycBank');
    if (search) search.value = name;
    if (hidden) hidden.value = name;
    // Close the dropdown after a selection
    const list = $('kycBankList');
    if (list) list.innerHTML = '';
    // Clear the field error (if any) for the bank selector
    const fe = $('FE_kycBank');
    if (fe) fe.textContent = '';
}

// Hide the dropdown when clicking outside the search wrapper
function closeBankListOnOutside(e) {
    const wrap = document.querySelector('.bank-search-wrap');
    if (wrap && !wrap.contains(e.target)) {
        const list = $('kycBankList');
        if (list) list.innerHTML = '';
    }
}

document.addEventListener('click', closeBankListOnOutside);

document.addEventListener('keydown', function(e) {
    if (e.key === 'Escape') {
        const list = $('kycBankList');
        if (list) list.innerHTML = '';
    }
});

async function submitBankAccount() {
    const bank = $('kycBank')?.value || kycSelectedBank;
    const accountNum = $('kycAccountNum')?.value?.trim();
    const accountName = $('kycAccountName')?.value?.trim() || null;
    if (!bank) { toast('Select your bank', 'warning'); return; }
    if (!accountNum || accountNum.length !== 10) { toast('Enter a valid 10-digit account number', 'warning'); return; }
    // Defensive: the button is disabled until consent, but never trust the DOM alone.
    if (!$('kycBankConsent')?.checked) { toast('Tick the consent box to authorize saving your bank account', 'warning'); return; }
    clearFieldErrors();
    const res = await apiPost('/kyc/bank-account', {
        bankName: bank, accountNumber: accountNum, accountName: accountName,
        consentToBankVerification: true,
    });
    if (res) {
        // Update state.user with the escrow identity from the response
        if (res.escrowId) state.user.escrowId = res.escrowId;
        if (res.credentialVersion != null) state.user.credentialVersion = res.credentialVersion;
        if (res.kycStatus) state.user.kycStatus = res.kycStatus;
        toast((res.kycStatus === 'Verified') ? 'KYC complete! Your Escrow ID is now active.' : 'Bank account saved!', 'success');
        closeModal();
        loadKyc();
    } else if (state.lastValidationErrors) {
        showFieldErrors(state.lastValidationErrors);
    }
}

Object.assign(window, {
    loadKyc,
    showBvnVerification, submitBvnVerification,
    showBankAccountForm, submitBankAccount,
    toggleKycConsent,
    showBankList, filterBanks, selectBank,
});

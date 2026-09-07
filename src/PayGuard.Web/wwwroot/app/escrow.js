/* 
   JS  PayGuard Test App  Escrow (Payment Links)
    */

//  Seller: Load Payment Links 
async function loadPaymentLinks() {
    if (state.activeRole !== 'Seller') {
        toast('Switch to Seller role to create Escrow links', 'warning');
        switchView('dashboard');
        return;
    }

    // Refresh profile to get latest escrowId and kycStatus
    var profile = await apiGet('/auth/profile');
    if (profile && state.user) {
        if (profile.escrowId) state.user.escrowId = profile.escrowId;
        if (profile.kycStatus) state.user.kycStatus = profile.kycStatus;
    }

    renderLoading();
    const main = $('mainContent');
    
    // Helper: silent API call with a single retry on failure
    async function apiGetWithRetry(path) {
        var result = await apiGet(path, { silent: true });
        if (result === null) {
            // Notify user of the retry, then wait 1s and try once more
            toast('Retrying...', 'info');
            await new Promise(function(r) { setTimeout(r, 1000); });
            result = await apiGet(path, { silent: true });
        }
        return result;
    }
    
    const [links, analytics] = await Promise.all([
        apiGetWithRetry('/payment-links'),
        apiGetWithRetry('/payment-links/analytics'),
    ]);

    const items = Array.isArray(links) ? links : [];

    // Check if seller can create payment links.
    // If seller already has an EscrowID, treat as KYC-okay regardless of kycStatus.
    // The seller only needs to complete KYC again if they've hit a volume threshold.
    const kycOk = !!state.user?.escrowId;
    const generateBtnHtml = kycOk
        ? '<button class="btn btn-sm btn-primary" onclick="showCreatePaymentLink()">'+iconSvg('plus-circle')+' Generate Link</button>'
        : '<div class="alert alert-warning" style="margin-bottom:12px;font-size:12px">Your KYC status must be <strong>Verified</strong> to generate payment links. '+
          (state.user?.kycStatus === 'Rejected' ? 'Your KYC was rejected. Please resubmit your documents from the KYC page.' :
           state.user?.kycStatus === 'Pending' ? 'Your KYC is pending review. Please wait for admin approval.' :
           'Complete KYC verification to receive your Escrow ID and start generating payment links.')+
          '</div>';

    main.innerHTML =
    '<div class="section-header"><h2>Escrow Links</h2><div class="subtitle">Create shareable payment links for buyers</div>'+
        '<div class="actions">'+generateBtnHtml+
        '<button class="btn btn-sm btn-outline" onclick="loadPaymentLinks()">'+iconSvg('refresh')+' Refresh</button></div></div>'+

    (analytics ? '<div class="stats-grid" style="grid-template-columns:repeat(auto-fill,minmax(200px,1fr));margin-bottom:20px">'+
        '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('payment-links')+'<div class="stat-label">Total</div></div><div class="stat-value blue">'+analytics.totalLinks+'</div><div class="stat-sub">All payment links</div></div>'+
        '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('check-circle')+'<div class="stat-label">Active</div></div><div class="stat-value green">'+analytics.activeLinks+'</div><div class="stat-sub">Currently live links</div></div>'+
        '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('trending-up')+'<div class="stat-label">Conversion</div></div><div class="stat-value">'+formatPercent(analytics.conversionRate)+'</div><div class="stat-sub">Redeemed / total</div></div>'+
        '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('dollar-sign')+'<div class="stat-label">Volume</div></div><div class="stat-value purple">'+formatMoney(analytics.totalVolume)+'</div><div class="stat-sub">Total escrow value</div></div></div>' : '')+

    (items.length === 0 ? '<div class="empty-state"><div class="icon">'+icons['payment-links']+'</div><h3>No escrow links yet</h3><p>Create your first link to share with buyers.</p>'+
        (kycOk
            ? '<button class="btn btn-primary" onclick="showCreatePaymentLink()">Generate Link</button>'
            : '<p style="font-size:12px;color:var(--text-dim);margin-top:8px">KYC must be Verified to generate links'+
              (state.user?.kycStatus === 'Rejected' ? ' (your KYC was rejected)' :
               state.user?.kycStatus === 'Pending' ? ' (your KYC is pending)' :
               ' — complete KYC first.')+'</p>')+'</div>'
        : '<div class="table-container"><table><thead><tr><th>Description</th><th>Category</th><th>Amount</th><th>Status</th><th>Views</th><th>Created</th><th></th></tr></thead><tbody>'+
        items.map(l => '<tr><td>'+(function(){ var dp=parseDescription(l.description); return (dp.category?'<span style="font-size:10px;color:var(--text-dim);display:block">'+esc(dp.category)+'</span>':'')+'<span>'+esc(trunc(dp.text,30))+'</span>'; })()+'</td>'+
            '<td><span class="badge badge-blue">'+esc(l.category||'-')+'</span></td>'+
            // The seller sees their PAYOUT for each link, not the full escrow
            // value: (escrowAmount - platform fee) + delivery fee. The backend
            // computes SellerPayout per link; fall back to the old value for
            // stale cached payloads that predate the field.
            '<td><strong>'+formatMoney(l.sellerPayout != null ? l.sellerPayout : (l.escrowAmount||l.totalPrice/1.01))+'</strong></td>'+
            '<td>'+statusBadge(l.status)+' '+((l.linkType || 'Directed') === 'Open' ? '<span class="badge badge-yellow">Open</span>' : '<span class="badge badge-teal">Directed</span>')+'</td>'+
            '<td>'+(l.viewCount||0)+'</td>'+
            '<td>'+formatDate(l.createdAt)+'</td>'+
            '<td><div class="btn-group">'+
                (l.status === 'Cancelled'
                    ? '<button class="btn btn-sm btn-outline" disabled title="This payment link is cancelled" style="opacity:0.45;cursor:not-allowed">'+iconSvg('eye')+' View</button>'
                    : '<button class="btn btn-sm btn-primary" onclick="showLinkGeneratedModal(\''+esc(l.shareUrl||l.token)+'\')">'+iconSvg('eye')+' Link</button>')+
                '<button class="btn btn-sm btn-outline" onclick="cancelPaymentLink(\''+l.id+'\')">Cancel</button></div></td></tr>'
        ).join('')+'</tbody></table></div>');
}

//  Generated Link Modal with Copy/Close (Requirement #4) 
function showLinkGeneratedModal(shareUrl) {
    closeModal();
    const fullUrl = shareUrl && shareUrl.startsWith('http') ? shareUrl : window.location.origin + '/pay/' + shareUrl;
    
    openModal(480,
        '<h3> Payment Link Generated</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Share this link with buyers. They can view the item details and pay into escrow.</p>'+
        '<div class="card" style="background:var(--bg);border:1px solid var(--accent);padding:14px;word-break:break-all;font-family:monospace;font-size:12px">'+
            esc(fullUrl)+
        '</div>'+
        '<div class="modal-actions" style="margin-top:16px">'+
            '<button class="btn btn-primary" onclick="copyToClipboard(\''+esc(fullUrl)+'\')"> Copy Link</button>'+
            '<button class="btn btn-outline" onclick="closeModal()">Close</button>'+
        '</div>'
    );
}

function copyToClipboard(text) {
    navigator.clipboard.writeText(text).then(() => toast('Link copied to clipboard!', 'success')).catch(() => {
        // Fallback
        const ta = document.createElement('textarea');
        ta.value = text; ta.style.position='fixed'; ta.style.opacity='0';
        document.body.appendChild(ta); ta.select(); document.execCommand('copy'); document.body.removeChild(ta);
        toast('Link copied!', 'success');
    });
}

//  Create Escrow Link — Step 1: choose Directed or Open, verify buyer for Directed
function showCreatePaymentLink() {
    // Defense-in-depth: guard against console-invoked calls from unverified/rejected accounts
    if (state.user?.kycStatus !== 'Verified' || !state.user?.escrowId) {
        if (state.user?.kycStatus === 'Rejected') {
            toast('Your KYC was rejected. Please resubmit your documents from the KYC page before generating payment links.', 'warning');
        } else if (state.user?.kycStatus === 'Pending') {
            toast('Your KYC is pending review. Please wait for admin approval before generating payment links.', 'warning');
        } else {
            toast('Complete KYC verification to receive your Escrow ID before generating payment links.', 'warning');
        }
        return;
    }
    state.paymentImages = [];
    state.verifiedBuyer = null;
    state.verifiedBuyerPublicId = null;
    selectLinkType('Directed');
    openModal(560,
        '<h3> Create Escrow Link</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Escrow links are either <strong>Directed</strong> (locked to one intended buyer) or <strong>Open</strong> (any verified buyer who accepts first claims it). Directed is recommended.</p>'+
        '<div style="display:flex;gap:10px;margin-bottom:16px">'+
            '<button class="btn btn-primary" id="ltBtnDirected" style="flex:1" onclick="selectLinkType(\'Directed\')"> Directed — specific buyer</button>'+
            '<button class="btn btn-outline" id="ltBtnOpen" style="flex:1" onclick="selectLinkType(\'Open\')"> Open — anyone can claim</button></div>'+
        '<div id="ltDirectedPanel">'+
            '<div class="form-group"><label>Intended Buyer EscrowID *</label>'+
            '<input type="text" id="plBuyerId" placeholder="e.g. 7K4M-8QRT-C" style="font-family:monospace;letter-spacing:1px" onkeydown="if(event.key===\'Enter\')verifyBuyerEscrowId()"></div>'+
            '<div id="plBuyerVerified" style="display:none;margin-bottom:16px"></div>'+
            '<div id="plBuyerError" style="display:none;color:var(--danger);font-size:13px;margin-bottom:12px"></div>'+
        '</div>'+
        '<div id="ltOpenPanel" class="alert alert-info" style="display:none;margin-bottom:12px;font-size:12px">'+
            '<strong>Open links</strong> have no fixed buyer: the first verified buyer to accept becomes the buyer. They expire sooner (24h by default) and redemption is rate-limited. Share the link anywhere — the first valid claim wins.</div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-primary" id="plVerifyBtn" onclick="verifyBuyerEscrowId()"> Verify Buyer</button>'+
            '<button class="btn btn-success" id="plContinueBtn" style="display:none" onclick="proceedToCreateLinkForm()"> Continue to Create Link</button></div>'
    );
}

// Toggles the link-type classification shown in the creation dialog
function selectLinkType(type) {
    state.linkType = type === 'Open' ? 'Open' : 'Directed';
    const directedPanel = $('ltDirectedPanel');
    const openPanel = $('ltOpenPanel');
    const btnD = $('ltBtnDirected');
    const btnO = $('ltBtnOpen');
    if (directedPanel) directedPanel.style.display = state.linkType === 'Directed' ? 'block' : 'none';
    if (openPanel) openPanel.style.display = state.linkType === 'Open' ? 'block' : 'none';
    if (btnD) { btnD.className = 'btn btn-' + (state.linkType === 'Directed' ? 'primary' : 'outline'); }
    if (btnO) { btnO.className = 'btn btn-' + (state.linkType === 'Open' ? 'primary' : 'outline'); }
    const verifyBtn = $('plVerifyBtn');
    const continueBtn = $('plContinueBtn');
    if (verifyBtn) verifyBtn.style.display = state.linkType === 'Directed' ? 'inline-flex' : 'none';
    if (continueBtn) continueBtn.style.display = state.linkType === 'Open' ? 'inline-flex' : 'none';
}

// Either continues straight to the form (Open) or requires buyer verification first (Directed)
function proceedToCreateLinkForm() {
    if (state.linkType === 'Open') { showCreatePaymentLinkForm(); return; }
    if (!state.verifiedBuyer || !state.verifiedBuyerPublicId) {
        const errEl = $('plBuyerError');
        if (errEl) { errEl.textContent = 'Please verify the intended buyer first';
        errEl.style.display = 'block'; }
        return;
    }
    showCreatePaymentLinkForm();
}

async function verifyBuyerEscrowId() {
    const publicId = $('plBuyerId')?.value?.trim().toUpperCase();
    const errEl = $('plBuyerError');
    const verifiedEl = $('plBuyerVerified');
    const verifyBtn = $('plVerifyBtn');
    const continueBtn = $('plContinueBtn');
    
    errEl.style.display = 'none';
    
    if (!publicId) {
        errEl.textContent = 'Please enter the buyer EscrowID';
        errEl.style.display = 'block';
        return;
    }
    
    verifyBtn.disabled = true;
    verifyBtn.innerHTML = '<span class="spinner-sm"></span> Verifying...';
    
    const res = await apiGet('/escrow/resolve/'+encodeURIComponent(publicId));
    
    if (res) {
        state.verifiedBuyer = res;
        // Strip hyphens before storing — backend expects exactly 9 chars (no hyphens)
        state.verifiedBuyerPublicId = publicId.replace(/-/g, '');
        const trustBand = res.trustBand || (res.trustScore >= 75 ? 'Excellent' : res.trustScore >= 40 ? 'Average' : 'Low');
        const trustColor = trustBand === 'Excellent' ? 'var(--success)' : trustBand === 'Average' ? 'var(--warning)' : 'var(--danger)';
        
        verifiedEl.style.display = 'block';
        verifiedEl.innerHTML =
            '<div class="pl-preview" style="border-color:var(--success-bg)">'+
                '<div style="text-align:center;min-width:70px">'+
                    '<div style="width:44px;height:44px;border-radius:50%;background:var(--success-bg);color:var(--success);display:flex;align-items:center;justify-content:center;font-weight:700;font-size:16px;margin:0 auto 4px">'+esc(res.firstName?.[0]||'B').toUpperCase()+'</div>'+
                    '<div style="font-size:10px;font-weight:600;color:var(--success)">Buyer</div>'+
                '</div>'+
                '<div class="pl-preview-info">'+
                    '<div class="pl-title">'+esc(res.firstName)+' '+esc(res.lastName)+'</div>'+
                    '<div class="pl-desc" style="margin-top:4px">'+' Trust Score: <strong style="color:'+trustColor+'">'+Math.round(res.trustScore)+'</strong> <span class="badge badge-'+(trustBand==='Excellent'?'green':trustBand==='Average'?'yellow':'red')+'">'+trustBand+'</span></div>'+
                '</div>'+
            '</div>';
        
        verifyBtn.style.display = 'none';
        continueBtn.style.display = 'inline-flex';
        toast('Buyer verified!', 'success');
    } else {
        state.verifiedBuyer = null;
        errEl.textContent = 'Buyer not found. Double-check the EscrowID and try again.';
        errEl.style.display = 'block';
        verifyBtn.disabled = false;
        verifyBtn.innerHTML = ' Verify Buyer';
    }
}

//  Create Payment Link — Step 2: Full Form (after buyer verified) 
function showCreatePaymentLinkForm() {
    const buyer = state.verifiedBuyer;
    if (!buyer) { showCreatePaymentLink(); return; }
    
    const trustBand = buyer.trustBand || (buyer.trustScore >= 75 ? 'Excellent' : buyer.trustScore >= 40 ? 'Average' : 'Low');
    const buyerInitials = ((buyer.firstName?.[0]||'')+(buyer.lastName?.[0]||'')).toUpperCase() || 'B';
    
    clearFieldErrors();
    openModal(580,
        '<h3> Generate '+(state.linkType==='Open'?'Open':'Directed')+' Escrow Link</h3>'+
        
        // Buyer info banner (DIRECTED only — Open links have no intended buyer)
        (state.linkType === 'Open'
            ? '<div class="alert alert-info" style="margin-bottom:16px;font-size:12px"><strong>Open link</strong> — the first verified buyer who accepts this link claims it. No buyer is locked.</div>'
            : '<div class="pl-preview" style="border-color:var(--success-bg);margin-bottom:16px">'+
                '<div style="text-align:center;min-width:70px">'+
                    '<div style="width:40px;height:40px;border-radius:50%;background:var(--success-bg);color:var(--success);display:flex;align-items:center;justify-content:center;font-weight:700;font-size:14px;margin:0 auto 4px">'+buyerInitials+'</div>'+
                    '<div style="font-size:9px;font-weight:600;color:var(--success)">Intended Buyer</div>'+
                '</div>'+
                '<div class="pl-preview-info">'+
                    '<div class="pl-title">'+esc(buyer.firstName)+' '+esc(buyer.lastName)+'</div>'+
                    '<div class="pl-desc">Trust Score: <strong>'+Math.round(buyer.trustScore)+'</strong> <span class="badge badge-'+(trustBand==='Excellent'?'green':trustBand==='Average'?'yellow':'red')+'">'+trustBand+'</span></div>'+
                '</div>'+
            '</div>')+
        
        '<div class="form-group"><label>Item Title *</label><input type="text" id="plDesc" placeholder="e.g. iPhone 14 Pro" oninput="updateFeePreview()"><div class="field-error" id="FE_plDesc"></div></div>'+
        '<div class="form-row">'+
            '<div class="form-group"><label>Unit Price (₦) *</label><input type="number" id="plPrice" placeholder="e.g. 500000" min="1" oninput="updateFeePreview()"><div class="field-error" id="FE_plPrice"></div></div>'+
            '<div class="form-group"><label>Quantity</label><input type="number" id="plQty" value="1" min="1" oninput="updateFeePreview()"><div class="field-error" id="FE_plQty"></div></div>'+
        '</div>'+
        '<div class="form-group"><label>Delivery Fee (₦) <span style="font-weight:400;font-size:11px;color:var(--text-muted)">— no 1% fee on delivery</span></label>'+
        '<input type="number" id="plDeliveryFee" placeholder="e.g. 5000" min="0" value="0" oninput="updateFeePreview()"><div class="field-error" id="FE_plDeliveryFee"></div></div>'+
        '<div class="form-row-3">'+
            '<div class="form-group"><label>Category</label><div class="select-wrapper"><select id="plCategory">'+
                '<option value="Electronics">Electronics</option>'+
                '<option value="Fashion">Fashion</option>'+
                '<option value="Services">Services</option>'+
                '<option value="Vehicles">Vehicles</option>'+
                '<option value="RealEstate">Real Estate</option>'+
                '<option value="Food">Food</option>'+
                '<option value="Other">Other</option>'+
            '</select><div class="field-error" id="FE_plCategory"></div></div></div>'+
            '<div class="form-group"><label>Currency</label><div class="select-wrapper"><select id="plCurrency"><option value="NGN">NGN</option></select><div class="field-error" id="FE_plCurrency"></div></div></div>'+
            '<div class="form-group"><label>Inspection</label><div class="select-wrapper"><select id="plInspection">'+
                '<option value="0">None</option>'+
                '<option value="24">24 hours</option>'+
                '<option value="48" selected>48 hours</option>'+
                '<option value="72">72 hours</option>'+
                '<option value="168">7 days</option>'+
            '</select><div class="field-error" id="FE_plInspection"></div></div></div>'+
        '</div>'+
        '<div class="form-group"><label>Detailed Description</label><textarea id="plDetail" rows="2" placeholder="Describe the item in detail..."></textarea><div class="field-error" id="FE_plDetail"></div></div>'+

        // Product images upload
        '<div class="form-group"><label>Product Images * (at least 1 required)</label>'+
        '<div class="image-upload-area" id="imageUploadArea" onclick="document.getElementById(\'imgFileInput\').click()">'+
            '<div style="font-size:28px;margin-bottom:8px"></div>'+
            '<div style="font-size:13px;color:var(--text-muted)">Click to add product images</div>'+
            '<div style="font-size:11px;color:var(--text-dim);margin-top:4px">Max 5 images</div>'+
        '</div>'+
        '<input type="file" id="imgFileInput" accept="image/*" multiple style="display:none" onchange="handleImageUpload(event)">'+
        '<div class="image-preview-grid" id="imagePreviewGrid"></div></div>'+

        '<div id="feePreview" style="padding:12px;background:var(--bg);border:1px solid var(--border);border-radius:var(--radius);margin-bottom:16px;font-size:13px"></div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="showCreatePaymentLink()">Back</button>'+
            '<button class="btn btn-primary" onclick="createPaymentLink()">Generate Link</button></div>'
    );
    setTimeout(updateFeePreview, 100);
}

//  Image Upload Handler 
function handleImageUpload(event) {
    const files = event.target.files;
    if (!files || files.length === 0) return;
    
    const maxImages = 5;
    const remaining = maxImages - state.paymentImages.length;
    const toAdd = Math.min(files.length, remaining);
    
    for (let i = 0; i < toAdd; i++) {
        const file = files[i];
        const reader = new FileReader();
        reader.onload = function(e) {
            state.paymentImages.push({
                dataUrl: e.target.result,
                name: file.name,
                size: file.size,
            });
            renderImagePreviews();
        };
        reader.readAsDataURL(file);
    }
    
    if (files.length > remaining) {
        toast('Max '+maxImages+' images allowed', 'warning');
    }
}

function renderImagePreviews() {
    const grid = $('imagePreviewGrid');
    const area = $('imageUploadArea');
    if (!grid || !area) return;
    
    if (state.paymentImages.length > 0) {
        area.classList.add('has-images');
        area.innerHTML = '<div style="font-size:13px;color:var(--success)"> '+state.paymentImages.length+' image(s) added  click to add more</div>';
    } else {
        area.classList.remove('has-images');
        area.innerHTML = '<div style="font-size:28px;margin-bottom:8px"></div>'+
            '<div style="font-size:13px;color:var(--text-muted)">Click to add product images</div>'+
            '<div style="font-size:11px;color:var(--text-dim);margin-top:4px">Max 5 images</div>';
    }
    
    grid.innerHTML = state.paymentImages.map((img, i) =>
        '<div class="image-preview-item">'+
            '<img src="'+img.dataUrl+'" alt="Product image '+(i+1)+'">'+
            '<button class="remove-img" onclick="removeImage('+i+')">×</button>'+
        '</div>'
    ).join('');
}

function removeImage(index) {
    state.paymentImages.splice(index, 1);
    renderImagePreviews();
}

function updateFeePreview() {
    const price = parseFloat($('plPrice')?.value) || 0;
    const qty = parseInt($('plQty')?.value) || 1;
    const deliveryFee = parseFloat($('plDeliveryFee')?.value) || 0;
    const itemTotal = price * qty;
    const sellerFee = itemTotal * 0.01;
    const payout = (itemTotal - sellerFee) + deliveryFee;
    const fp = $('feePreview');
    if (fp) {
        var html = ' <strong>Item Price:</strong> '+formatMoney(itemTotal);
        if (deliveryFee > 0) {
            html += '<br> <strong>Delivery Fee:</strong> '+formatMoney(deliveryFee)+' <span style="font-size:11px;color:var(--text-muted)">(no 1% fee)</span>';
        }
        html += '<br> <strong>Platform Fee (1%):</strong> -'+formatMoney(sellerFee)+
            '<br> <strong>Your Payout:</strong> <span style="color:var(--success)">'+formatMoney(payout)+'</span>';
        fp.innerHTML = html;
    }
}

async function createPaymentLink() {
    const buyer = state.verifiedBuyer;
    const linkType = state.linkType === 'Open' ? 'Open' : 'Directed';
    if (linkType === 'Directed' && !buyer) {
        toast('Please verify the intended buyer first', 'warning');
        showCreatePaymentLink();
        return;
    }
    
    const description = $('plDesc')?.value?.trim();
    var detailedDescription = $('plDetail')?.value?.trim() || description;
    const category = $('plCategory')?.value || 'Other';
    const quantity = parseInt($('plQty')?.value) || 1;
    const unitPrice = parseFloat($('plPrice')?.value);
    const currency = $('plCurrency')?.value || 'NGN';
    const inspectionWindowHours = parseInt($('plInspection')?.value) || 0;

    if (!description) { toast('Description is required', 'warning'); return; }
    // Ensure DetailedDescription meets 10-char minimum (backend validation rule)
    if (!detailedDescription || detailedDescription.length < 10) {
        detailedDescription = description + ' - ' + (detailedDescription || 'standard item');
        if (detailedDescription.length < 10) detailedDescription = description + ' - standard item purchase';
    }
    if (!unitPrice || unitPrice <= 0) { toast('Price must be positive', 'warning'); return; }
    // Require at least 1 image (Requirement #6)
    if (state.paymentImages.length === 0) { toast('Please add at least 1 product image', 'warning'); return; }

    const deliveryFee = parseFloat($('plDeliveryFee')?.value) || 0;

    // Upload images first (simulated - send as data URLs)
    const imageUrls = state.paymentImages.map(img => img.dataUrl);

    clearFieldErrors();
    const res = await apiPost('/payment-links', {
        description, detailedDescription, category,
        quantity, unitPrice, currency, inspectionWindowHours,
        deliveryFee,
        imageUrls: imageUrls,
        linkType: linkType,
        // Only DIRECTED links carry the intended buyer's escrow identity
        buyerPublicId: linkType === 'Directed' ? state.verifiedBuyerPublicId : undefined,
    });
    if (res) {
        toast('Payment link created!', 'success');
        closeModal();
        loadPaymentLinks();

        // Show the generated link modal (Requirement #4)
        if (res.shareUrl) {
            setTimeout(() => showLinkGeneratedModal(res.shareUrl), 500);
        }
    } else if (state.lastValidationErrors) {
        // Show inline field errors next to each input
        showFieldErrors(state.lastValidationErrors);
    }
}

async function cancelPaymentLink(id) {
    if (!confirm('Cancel this payment link?')) return;
    const res = await apiDel('/payment-links/'+id);
    if (res) { toast('Payment link cancelled', 'success'); loadPaymentLinks(); }
}

//  Buyer: Verify/Paste Payment Link (Requirement #7) 
function showPaymentLinkVerification() {
    closeModal();
    
    // Check if buyer has an EscrowID — required to redeem payment links
    const hasEscrowId = !!state.user?.escrowId;
    
    openModal(500,
        '<h3> Verify Payment Link</h3>'+
        (hasEscrowId
            ? '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Paste the seller\'s payment link or token below to view the item details and accept the transaction.</p>'+
              '<div class="form-group"><label>Payment Link / Token</label>'+
              '<input type="text" id="verifyLinkInput" placeholder="Paste the full URL or token here..." onkeydown="if(event.key===\'Enter\')verifyPaymentLink()"></div>'+
              '<div class="modal-actions">'+
                  '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
                  '<button class="btn btn-primary" onclick="verifyPaymentLink()"> Verify & View</button></div>'
            : '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">You need to complete KYC verification and receive your Escrow ID before you can redeem payment links.</p>'+
              '<div class="alert alert-warning" style="margin-bottom:16px">Visit your profile to check your Escrow ID status, then navigate to KYC Verification to complete the process.</div>'+
              '<div class="modal-actions">'+
                  '<button class="btn btn-outline" onclick="closeModal()">Close</button></div>'
        )
    );
}

async function verifyPaymentLink() {
    const input = $('verifyLinkInput')?.value?.trim();
    if (!input) { toast('Please paste the payment link', 'warning'); return; }
    
    // Extract token from URL if full URL was provided
    let token = input;
    if (input.includes('/pay/')) {
        token = input.split('/pay/').pop().split('?')[0];
    }
    
    const link = await apiGet('/payment-links/'+token);
    if (!link) return;
    
    state.sellerInfo = link;
    showPaymentLinkAcceptView(link, token);
}

function showPaymentLinkAcceptView(link, token) {
    closeModal();
    const sellerName = link.sellerName || link.sellerUsername || 'Seller';
    const sellerPhone = link.sellerPhone || '-';
    const sellerTrust = link.sellerTrustScore || '?';
    const sellerInitials = (sellerName?.[0]||'S').toUpperCase();
    
    // Buyer must enter their details if not already filled
    const buyerUsername = state.user?.username || 'Not set';
    const buyerTrust = state.user?.trustScore || '?';
    
    openModal(620,
        '<h3> Payment Link Details</h3>'+
        
        // Seller info (Requirement #5, #10)
        '<div class="pl-preview">'+
            '<div style="text-align:center;min-width:80px">'+
                '<div style="width:48px;height:48px;border-radius:50%;background:var(--success-bg);color:var(--success);display:flex;align-items:center;justify-content:center;font-weight:700;font-size:18px;margin:0 auto 4px">'+sellerInitials+'</div>'+
                '<div style="font-size:11px;font-weight:600">Seller</div>'+
            '</div>'+
            '<div class="pl-preview-info">'+
                '<div class="pl-title">'+esc(sellerName)+'</div>'+
                '<div class="pl-desc"> '+esc(sellerPhone)+' | Trust: '+sellerTrust+'</div>'+
            '</div>'+
        '</div>'+

        // Buyer info
        '<div class="pl-preview" style="border-color:var(--info-bg)">'+
            '<div style="text-align:center;min-width:80px">'+
                '<div style="width:48px;height:48px;border-radius:50%;background:var(--info-bg);color:var(--info);display:flex;align-items:center;justify-content:center;font-weight:700;font-size:18px;margin:0 auto 4px">'+(state.user?.firstName?.[0]||'B').toUpperCase()+'</div>'+
                '<div style="font-size:11px;font-weight:600">You (Buyer)</div>'+
            '</div>'+
            '<div class="pl-preview-info">'+
                '<div class="pl-title">@'+esc(buyerUsername)+'</div>'+
                '<div class="pl-desc">Trust: '+buyerTrust+'</div>'+
            '</div>'+
        '</div>'+

        // Product info with images
        '<div class="modal-section"><div class="modal-section-title">Product Details</div>'+
        (link.imageUrls && link.imageUrls.length > 0 ? 
            '<div class="pl-preview-images" style="margin-bottom:10px">'+
                link.imageUrls.slice(0, 3).map(url => 
                    url.startsWith('data:') 
                    ? '<img src="'+url+'" alt="Product">'
                    : '<img src="'+(url||'data:image/svg+xml,<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" fill="%23334155"><rect width="24" height="24" rx="4"/></svg>')+'" alt="Product">'
                ).join('')+
                (link.imageUrls.length > 3 ? '<div style="width:64px;height:64px;border-radius:8px;background:var(--bg-card);display:flex;align-items:center;justify-content:center;font-size:12px;color:var(--text-muted)">+'+(link.imageUrls.length-3)+'</div>' : '')+
            '</div>' : '')+
        '<div class="detail-grid">'+
            '<div class="detail-item"><span class="detail-label">Item</span><span class="detail-value">'+(function(){ var dp=parseDescription(link.description); return (dp.category?'<span style="font-size:10px;color:var(--text-dim);display:block">'+esc(dp.category)+'</span>':'')+'<span>'+esc(dp.text||'-')+'</span>'; })()+'</span></div>'+
            '<div class="detail-item"><span class="detail-label">Category</span><span class="detail-value">'+statusBadge(link.category||'Other')+'</span></div>'+
            '<div class="detail-item"><span class="detail-label">Item Price</span><span class="detail-value" style="font-size:18px;font-weight:700">'+formatMoney(link.escrowAmount||link.totalPrice/1.01)+'</span></div>'+
            (link.deliveryFee > 0 ? '<div class="detail-item"><span class="detail-label">Delivery Fee</span><span class="detail-value">'+formatMoney(link.deliveryFee)+' <span style="font-size:11px;color:var(--text-muted)">(no fee)</span></span></div>' : '')+
            '<div class="detail-item"><span class="detail-label">Platform Fee (1%)</span><span class="detail-value" style="color:var(--warning)">+'+formatMoney(link.buyerFee||(link.totalPrice||0)*0.01)+'</span></div>'+
            '<div class="detail-item"><span class="detail-label">Quantity</span><span class="detail-value">'+(link.quantity||1)+'</span></div>'+
            '<div class="detail-item"><span class="detail-label">Total to Pay</span><span class="detail-value" style="color:var(--accent);font-size:18px;font-weight:700">'+formatMoney(link.totalPrice||link.escrowAmount)+'</span></div>'+
        '</div>'+
        '<div style="font-size:12px;color:var(--text-muted);margin-top:8px">'+esc(link.detailedDescription||'')+'</div></div>'+

        // Accept/Reject transaction (Requirement #7)
        '<div class="alert alert-info" style="margin-bottom:16px">'+
            'By accepting this transaction, an escrow will be created. You can proceed to payment after acceptance.'+
        '</div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Close</button>'+
            '<button class="btn btn-success" onclick="acceptPaymentLink(\''+token+'\')"> Accept & Create Escrow</button>'+
            '<button class="btn btn-danger" onclick="rejectPaymentLink()"> Reject</button>'+
        '</div>'
    );
}

async function acceptPaymentLink(token) {
    const link = state.sellerInfo;
    if (!link) { toast('Link information not found', 'error'); return; }
    
    // Call the redeem endpoint which creates the escrow transaction
    const res = await apiPost('/payment-links/'+token+'/redeem');
    if (res) {
        toast('Escrow created! You can now proceed to payment.', 'success');
        closeModal();
        // Navigate to transactions to see it
        switchView('transactions');
        // If there's a transaction ID, show it
        if (res.transactionId) {
            setTimeout(() => showTransactionDetail(res.transactionId), 500);
        }
    }
}

function rejectPaymentLink() {
    state.sellerInfo = null;
    toast('Transaction rejected.', 'info');
    closeModal();
}

Object.assign(window, {
    loadPaymentLinks, showCreatePaymentLink, createPaymentLink,
    cancelPaymentLink, showLinkGeneratedModal, copyToClipboard,
    updateFeePreview, handleImageUpload, renderImagePreviews, removeImage,
    showPaymentLinkVerification, verifyPaymentLink,
    showPaymentLinkAcceptView, acceptPaymentLink, rejectPaymentLink,
    verifyBuyerEscrowId, showCreatePaymentLinkForm,
    selectLinkType, proceedToCreateLinkForm,
});

/* 
   JS  PayGuard Test App  Mock Flow Wizard
   Step-by-step guided wizard for end-to-end mock testing.
   Also provides one-click mock action buttons.
    */

// ── Mock Mode State ────────────────────────────────────────────────
// Every entry point in this file is behind the server-advertised capability flag.
// The flag is fetched once at boot into state.mockEnabled and defaults to false, so
// "mock is off" is the state that survives a failed or unanswered capability check.
function mockSurfacesAvailable() {
    return state.mockEnabled === true;
}

// Guard used by the wizard, the quick-flow runner and the toggle. Returns true when
// the caller may proceed; otherwise it has already told the user why not.
function requireMockSurfaces(what) {
    if (mockSurfacesAvailable()) return true;
    toast('Mock ' + what + ' is unavailable in this environment', 'warning');
    return false;
}

// Toggle mock action visibility on transaction rows
function toggleMockActions() {
    if (!requireMockSurfaces('actions')) return;
    state.showMockActions = !state.showMockActions;
    if (state.showMockActions) {
        toast('Mock actions visible on transaction rows', 'info');
    } else {
        toast('Mock actions hidden', 'info');
    }
    // Refresh current view to show/hide buttons
    if (state.view === 'transactions') loadTransactions();
}

// ── Mock Flow Wizard Entry Point ──────────────────────────────────

function showMockFlowWizard() {
    if (!requireMockSurfaces('flow')) return;
    closeModal();
    openModal(720,
        '<h3> Mock Flow Wizard</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px;text-align:center">'+
            'Walk through the complete escrow lifecycle step by step. '+
            'Each stage auto-fills mock data for testing.</p>'+

        // Step 1: Choose role
        '<div id="mf-step-1" class="mf-step active">'+
            '<div class="mf-step-header"><span class="mf-step-num">1</span> Choose Your Role</div>'+
            '<div class="mf-step-body">'+
                '<p style="color:var(--text-muted);margin-bottom:16px">Select whether you want to act as a <strong>Buyer</strong> or <strong>Seller</strong> in this mock flow. A mock counterparty will be auto-created.</p>'+
                '<div class="mf-role-select">'+
                    '<button class="btn btn-lg '+(state.activeRole==='Buyer'?'btn-info':'btn-outline')+'" onclick="mfSetRole(\'buyer\')" id="mf-role-buyer">'+
                        iconSvg('eye')+' Act as Buyer</button>'+
                    '<button class="btn btn-lg '+(state.activeRole==='Seller'?'btn-success':'btn-outline')+'" onclick="mfSetRole(\'seller\')" id="mf-role-seller">'+
                        iconSvg('dollar-sign')+' Act as Seller</button>'+
                '</div>'+
                '<div class="mf-counterparty-info" id="mf-counterparty-info" style="margin-top:16px;display:none">'+
                    '<div class="alert alert-info">Checking counterparty status...</div>'+
                '</div>'+
            '</div>'+
            '<div class="mf-step-actions"><button class="btn btn-primary" onclick="mfProceedToStep2()">Continue →</button></div>'+
        '</div>'+

        // Step 2: Configure + Create Transaction
        '<div id="mf-step-2" class="mf-step" style="display:none">'+
            '<div class="mf-step-header"><span class="mf-step-num">2</span> Configure Escrow</div>'+
            '<div class="mf-step-body">'+
                '<div class="form-group"><label>Item Description</label>'+
                '<input id="mf-item-desc" value="iPhone 14 Pro Max 256GB - Brand New" placeholder="Describe the item..."></div>'+
                '<div class="form-row">'+
                    '<div class="form-group"><label>Amount (₦)</label>'+
                    '<input id="mf-amount" type="number" value="50000" min="1000"></div>'+
                    '<div class="form-group"><label>Category</label>'+
                    '<select id="mf-category"><option value="Electronics">Electronics</option>'+
                    '<option value="Fashion">Fashion</option><option value="Services">Services</option>'+
                    '<option value="Vehicles">Vehicles</option><option value="Other">Other</option></select></div>'+
                '</div>'+
            '</div>'+
            '<div class="mf-step-actions">'+
                '<button class="btn btn-outline" onclick="mfGoToStep(1)">← Back</button>'+
                '<button class="btn btn-primary" onclick="mfCreateTransaction()"> Create Escrow</button></div>'+
        '</div>'+

        // Steps 3-9: Flow steps
        '<div id="mf-step-3" class="mf-step" style="display:none">'+
            '<div class="mf-step-header"><span class="mf-step-num">3</span> Fund Escrow</div>'+
            '<div class="mf-step-body mf-step-result" id="mf-step-3-body">'+
                '<p>Click below to fund the escrow transaction. The mock payment adapter will auto-confirm.</p>'+
            '</div>'+
            '<div class="mf-step-actions">'+
                '<button class="btn btn-primary" id="mf-do-3" onclick="mfDoStep(3, \'fund\')"> Fund Escrow</button>'+
                '<span id="mf-spinner-3" style="display:none"><span class="spinner-sm"></span> Processing...</span>'+
            '</div>'+
        '</div>'+

        '<div id="mf-step-4" class="mf-step" style="display:none">'+
            '<div class="mf-step-header"><span class="mf-step-num">4</span> Dispatch Item</div>'+
            '<div class="mf-step-body mf-step-result" id="mf-step-4-body">'+
                '<p>Submit dispatch details. A mock rider "Emeka Nwosu" will be assigned.</p>'+
            '</div>'+
            '<div class="mf-step-actions">'+
                '<button class="btn btn-primary" id="mf-do-4" onclick="mfDoStep(4, \'dispatch\')"> Submit Dispatch</button>'+
                '<span id="mf-spinner-4" style="display:none"><span class="spinner-sm"></span> Processing...</span>'+
            '</div>'+
        '</div>'+

        '<div id="mf-step-5" class="mf-step" style="display:none">'+
            '<div class="mf-step-header"><span class="mf-step-num">5</span> Confirm Delivery</div>'+
            '<div class="mf-step-body mf-step-result" id="mf-step-5-body">'+
                '<p>Confirm that the item has been delivered and inspected. The delivery PIN will be auto-entered.</p>'+
            '</div>'+
            '<div class="mf-step-actions">'+
                '<button class="btn btn-primary" id="mf-do-5" onclick="mfDoStep(5, \'confirm-delivery\')"> Confirm Delivery</button>'+
                '<span id="mf-spinner-5" style="display:none"><span class="spinner-sm"></span> Processing...</span>'+
            '</div>'+
        '</div>'+

        '<div id="mf-step-6" class="mf-step" style="display:none">'+
            '<div class="mf-step-header"><span class="mf-step-num">6</span> Release Funds</div>'+
            '<div class="mf-step-body mf-step-result" id="mf-step-6-body">'+
                '<p>Release the funds from escrow to the seller (if no dispute).</p>'+
            '</div>'+
            '<div class="mf-step-actions">'+
                '<button class="btn btn-primary" id="mf-do-6" onclick="mfDoStep(6, \'release\')"> Release Funds</button>'+
                '<span id="mf-spinner-6" style="display:none"><span class="spinner-sm"></span> Processing...</span>'+
            '</div>'+
        '</div>'+

        // Dispute path
        '<div id="mf-step-d1" class="mf-step" style="display:none">'+
            '<div class="mf-step-header"><span class="mf-step-num">D1</span> Open Dispute</div>'+
            '<div class="mf-step-body mf-step-result" id="mf-step-d1-body">'+
                '<p>Open a dispute if the item is not as described or there are issues.</p>'+
            '</div>'+
            '<div class="mf-step-actions">'+
                '<button class="btn btn-danger" id="mf-do-d1" onclick="mfDoStep(\'d1\', \'dispute\')"> Open Dispute</button>'+
                '<span id="mf-spinner-d1" style="display:none"><span class="spinner-sm"></span> Processing...</span>'+
            '</div>'+
        '</div>'+

        '<div id="mf-step-d2" class="mf-step" style="display:none">'+
            '<div class="mf-step-header"><span class="mf-step-num">D2</span> Resolve Dispute</div>'+
            '<div class="mf-step-body mf-step-result" id="mf-step-d2-body">'+
                '<p>Resolve the dispute (mock admin action — auto-resolves).</p>'+
            '</div>'+
            '<div class="mf-step-actions">'+
                '<button class="btn btn-success" id="mf-do-d2" onclick="mfDoStep(\'d2\', \'resolve-dispute\')"> Resolve in Buyer\'s Favor</button>'+
                '<span id="mf-spinner-d2" style="display:none"><span class="spinner-sm"></span> Processing...</span>'+
            '</div>'+
        '</div>'+

        '<div id="mf-step-d3" class="mf-step" style="display:none">'+
            '<div class="mf-step-header"><span class="mf-step-num">D3</span> Return Item</div>'+
            '<div class="mf-step-body mf-step-result" id="mf-step-d3-body">'+
                '<p>Submit return dispatch to send the item back to the seller.</p>'+
            '</div>'+
            '<div class="mf-step-actions">'+
                '<button class="btn btn-warning" id="mf-do-d3" onclick="mfDoStep(\'d3\', \'return\')"> Submit Return</button>'+
                '<span id="mf-spinner-d3" style="display:none"><span class="spinner-sm"></span> Processing...</span>'+
            '</div>'+
        '</div>'+

        '<div id="mf-step-d4" class="mf-step" style="display:none">'+
            '<div class="mf-step-header"><span class="mf-step-num">D4</span> Process Refund</div>'+
            '<div class="mf-step-body mf-step-result" id="mf-step-d4-body">'+
                '<p>Process the refund to complete the dispute lifecycle.</p>'+
            '</div>'+
            '<div class="mf-step-actions">'+
                '<button class="btn btn-primary" id="mf-do-d4" onclick="mfDoStep(\'d4\', \'refund\')"> Process Refund</button>'+
                '<span id="mf-spinner-d4" style="display:none"><span class="spinner-sm"></span> Processing...</span>'+
            '</div>'+
        '</div>'+

        // Results summary
        '<div id="mf-step-done" class="mf-step" style="display:none">'+
            '<div class="mf-step-header mf-step-done"><span class="mf-step-num" style="background:var(--success)">✓</span> Flow Complete!</div>'+
            '<div class="mf-step-body" id="mf-step-done-body" style="text-align:center;padding:24px">'+
                '<div style="font-size:48px;margin-bottom:16px"><span style="color:var(--success);font-size:1.2em">&#10003;</span></div>'+
                '<h3 style="margin-bottom:8px">Mock Flow Completed</h3>'+
                '<p style="color:var(--text-muted);margin-bottom:16px">All steps executed successfully. You can review the transaction in the Transactions view.</p>'+
                '<div id="mf-flow-summary" style="text-align:left;background:var(--bg);padding:12px;border-radius:var(--radius);margin-bottom:16px;font-size:12px"></div>'+
            '</div>'+
            '<div class="mf-step-actions">'+
                '<button class="btn btn-primary" onclick="closeModal();switchView(\'transactions\')">View Transactions</button>'+
                '<button class="btn btn-outline" onclick="showMockFlowWizard()">Run Again</button>'+
            '</div>'+
        '</div>'

    );

    // Check counterparty on load
    setTimeout(mfCheckCounterparty, 300);
}

// ── Mock Flow State ──────────────────────────────────────────────

let mfState = { txnId: null, steps: [], asBuyer: state.activeRole === 'Buyer' };

// ── Step 1 Helpers ───────────────────────────────────────────────

function mfSetRole(role) {
    var isBuyer = role === 'buyer';
    var buyerBtn = $('mf-role-buyer');
    var sellerBtn = $('mf-role-seller');
    if (buyerBtn) {
        buyerBtn.className = 'btn btn-lg ' + (isBuyer ? 'btn-info' : 'btn-outline');
    }
    if (sellerBtn) {
        sellerBtn.className = 'btn btn-lg ' + (!isBuyer ? 'btn-success' : 'btn-outline');
    }
    mfState.asBuyer = isBuyer;
    mfCheckCounterparty();
}

async function mfCheckCounterparty() {
    var infoEl = $('mf-counterparty-info');
    if (!infoEl) return;
    infoEl.style.display = 'block';

    try {
        var counterparties = await apiGet('/mock/counterparties');
        if (counterparties && Array.isArray(counterparties) && counterparties.length > 0) {
            var cp = mfState.asBuyer
                ? counterparties.find(c => c.role === 'Seller')
                : counterparties.find(c => c.role === 'Buyer');
            if (cp) {
                infoEl.innerHTML = '<div class="alert alert-success">'+
                    '<span style="color:var(--success)">&#10003;</span> Counterparty ready: <strong>'+esc(cp.firstName)+' '+esc(cp.lastName)+'</strong> ('+esc(cp.role)+')</div>';
            } else {
                infoEl.innerHTML = '<div class="alert alert-warning">Counterparty will be created when you proceed.</div>';
            }
        } else {
            infoEl.innerHTML = '<div class="alert alert-info">Creating counterparty accounts...</div>';
        }
    } catch (e) {
        infoEl.innerHTML = '<div class="alert alert-warning">Could not verify counterparty — will create on proceed.</div>';
    }
}

function mfProceedToStep2() {
    mfGoToStep(2);
}

function mfGoToStep(step) {
    // Hide all steps
    for (var i = 1; i <= 6; i++) {
        var el = $('mf-step-' + i);
        if (el) el.style.display = 'none';
    }
    ['d1', 'd2', 'd3', 'd4', 'done'].forEach(function(s) {
        var el = $('mf-step-' + s);
        if (el) el.style.display = 'none';
    });

    // Show target step
    var target = $('mf-step-' + step);
    if (target) target.style.display = 'block';
}

// ── Step 2: Create Transaction ───────────────────────────────────

async function mfCreateTransaction() {
    var desc = $('mf-item-desc')?.value?.trim() || 'Mock Item';
    var amount = parseFloat($('mf-amount')?.value) || 50000;
    var category = $('mf-category')?.value || 'Mock';

    var createBtn = document.querySelector('#mf-step-2 .btn-primary');
    if (createBtn) { createBtn.disabled = true; createBtn.innerHTML = '<span class="spinner-sm"></span> Creating...'; }

    try {
        var res = await apiPost('/mock/create', {
            amount: amount,
            description: desc,
            category: category,
            asBuyer: mfState.asBuyer
        });

        if (res) {
            mfState.txnId = res.id;
            mfState.steps = [{ step: 'create', success: true, data: res }];
            toast('Mock escrow created!', 'success');

            // Decide flow path
            if (mfState.asBuyer) {
                // Buyer path: fund → (wait for seller to dispatch) → confirm → ...
                // For mock flow, we auto-proceed as the seller would
                mfGoToStep(3); // Fund
            } else {
                // Seller path: wait for buyer to fund → dispatch → ...
                mfGoToStep(3); // Wait for funding, then fund as mock buyer
            }

            // Show txn ID in the step body
            var step3Body = $('mf-step-3-body');
            if (step3Body) {
                step3Body.innerHTML = '<p style="margin-bottom:8px"><span style="color:var(--success)">&#10003;</span> Transaction created: <strong>'+esc(res.reference||res.id)+'</strong></p>'+
                    '<p style="color:var(--text-muted)">Amount: '+formatMoney(res.amount)+' | Status: '+statusBadge(res.status)+'</p>';
            }
        }
    } catch (e) {
        toast('Failed to create mock escrow: ' + e.message, 'error');
    } finally {
        if (createBtn) { createBtn.disabled = false; createBtn.innerHTML = ' Create Escrow'; }
    }
}

// ── Step Execution ───────────────────────────────────────────────

async function mfDoStep(stepNum, action) {
    var txnId = mfState.txnId;
    if (!txnId) { toast('No active mock transaction', 'error'); return; }

    var doBtn = $('mf-do-' + stepNum);
    var spinner = $('mf-spinner-' + stepNum);
    var bodyEl = $('mf-step-' + stepNum + '-body');

    if (doBtn) { doBtn.style.display = 'none'; }
    if (spinner) { spinner.style.display = 'inline'; }

    try {
        var result;
        switch (action) {
            case 'fund':
                result = await apiPost('/mock/'+txnId+'/fund');
                break;
            case 'dispatch':
                result = await apiPost('/mock/'+txnId+'/dispatch');
                break;
            case 'confirm-delivery':
                result = await apiPost('/mock/'+txnId+'/confirm-delivery');
                break;
            case 'release':
                result = await apiPost('/mock/'+txnId+'/release');
                break;
            case 'dispute':
                result = await apiPost('/mock/'+txnId+'/dispute', { reason: 'Mock test dispute — item not as described' });
                break;
            case 'resolve-dispute':
                result = await apiPost('/mock/'+txnId+'/resolve-dispute', { inFavorOf: 'buyer' });
                break;
            case 'return':
                result = await apiPost('/mock/'+txnId+'/return');
                break;
            case 'refund':
                result = await apiPost('/mock/'+txnId+'/refund');
                break;
        }

        if (result) {
            mfState.steps.push({ step: action, success: true });
            if (bodyEl) {
                bodyEl.innerHTML = '<div class="alert alert-success"><span style="color:var(--success)">&#10003;</span> Step completed successfully!</div>'+
                    '<p style="color:var(--text-muted);font-size:12px">'+(JSON.stringify(result).substring(0,200))+'</p>';
            }

            // Advance to next step
            var nextStep = getNextStep(stepNum, action);
            if (nextStep === 'done') {
                showFlowSummary();
            } else {
                // Pre-populate next step body
                var nextBody = $('mf-step-' + nextStep + '-body');
                if (nextBody) {
                    var nextLabels = {
                        '3': 'Ready to fund the escrow.',
                        '4': 'Ready to submit dispatch.',
                        '5': 'Ready to confirm delivery.',
                        '6': 'Ready to release funds.',
                        'd1': 'Ready to open a dispute.',
                        'd2': 'Ready to resolve the dispute.',
                        'd3': 'Ready to submit return.',
                        'd4': 'Ready to process refund.',
                    };
                    nextBody.innerHTML = '<p>'+ (nextLabels[nextStep] || 'Next step ready.') +'</p>';
                }
                mfGoToStep(nextStep);
            }
        }
    } catch (e) {
        if (bodyEl) {
            bodyEl.innerHTML = '<div class="alert alert-danger"><span style="color:var(--danger)">&#10007;</span> Step failed: ' + esc(e.message) + '</div>';
        }
        toast('Mock step failed: ' + e.message, 'error');
    } finally {
        if (doBtn) { doBtn.style.display = ''; }
        if (spinner) { spinner.style.display = 'none'; }
    }
}

function getNextStep(currentStep, action) {
    // Happy path: create → fund → dispatch → confirm → release
    if (action === 'fund') return '4';     // dispatch
    if (action === 'dispatch') return '5'; // confirm delivery
    if (action === 'confirm-delivery') return '6'; // release
    if (action === 'release') return 'done';

    // Dispute path: dispute → resolve → return → refund
    if (action === 'dispute') return 'd2';    // resolve
    if (action === 'resolve-dispute') return 'd3'; // return
    if (action === 'return') return 'd4';      // refund
    if (action === 'refund') return 'done';

    return 'done';
}

function showFlowSummary() {
    mfGoToStep('done');
    var summaryEl = $('mf-flow-summary');
    if (!summaryEl) return;

    var stepsHtml = mfState.steps.map(function(s, i) {
        var icon = s.success ? '<span style="color:var(--success)">&#10003;</span>' : '<span style="color:var(--danger)">&#10007;</span>';
        return '<div style="padding:4px 0;border-bottom:1px solid var(--border);display:flex;gap:8px">'+
            '<span>'+icon+'</span><span style="font-weight:500">'+esc(s.step)+'</span>'+
            (s.success ? '<span style="color:var(--success);margin-left:auto">Success</span>' : '<span style="color:var(--danger);margin-left:auto">Failed</span>')+
        '</div>';
    }).join('');

    var allSuccess = mfState.steps.every(function(s) { return s.success; });

    summaryEl.innerHTML =
        '<div style="margin-bottom:8px;font-weight:600">Transaction: '+(mfState.txnId ? shortId(mfState.txnId) : '-')+'</div>'+
        '<div style="margin-bottom:8px;color:var(--text-muted)">'+(mfState.asBuyer?'Acted as Buyer':'Acted as Seller')+'</div>'+
        stepsHtml +
        '<div style="margin-top:8px;padding-top:8px;border-top:1px solid var(--border);font-weight:600;text-align:'+(allSuccess?'right;color:var(--success)':'right;color:var(--danger)')+'">'+
            (allSuccess ? '<span style="color:var(--success)">&#10003;</span> All ' + mfState.steps.length + ' steps completed' : '<span style="color:var(--danger)">&#10007;</span> Some steps failed')+
        '</div>';
}

// ── Quick Mock Flow (one-click complete flow) ──────────────────────

async function runQuickMockFlow(includeDispute) {
    if (!requireMockSurfaces('flow')) return;
    var confirmMsg = includeDispute
        ? 'Run complete mock flow with dispute?\n\nThis will:\n1. Create escrow\n2. Fund\n3. Dispatch\n4. Open dispute\n5. Resolve dispute\n6. Return item\n7. Refund\n\nAll with auto-generated mock data.'
        : 'Run complete mock flow?\n\nThis will:\n1. Create escrow\n2. Fund\n3. Dispatch\n4. Confirm delivery\n5. Release funds\n\nAll with auto-generated mock data.';

    if (!confirm(confirmMsg)) return;

    toast('Running mock flow...', 'info');
    var res = await apiPost('/mock/run-all', {
        amount: 50000,
        description: 'Mock Item — iPhone 14 Pro Max 256GB',
        asBuyer: state.activeRole === 'Buyer',
        includeDispute: !!includeDispute
    });

    if (res) {
        var successCount = (res.steps || []).filter(function(s) { return s.success; }).length;
        var totalCount = (res.steps || []).length;
        var allOk = res.allSuccessful;

        if (allOk) {
            toast('Mock flow complete! ' + successCount + '/' + totalCount + ' steps succeeded.', 'success');
        } else {
            toast('Mock flow: ' + successCount + '/' + totalCount + ' steps succeeded. Check details.', 'warning');
        }

        // Show summary modal
        closeModal();
        openModal(620,
            '<h3>'+(allOk?'<span style="color:var(--success)">&#10003;</span> Mock Flow Complete':'<span style="color:var(--warning)">&#9888;</span> Mock Flow Results')+'</h3>'+
            '<p style="color:var(--text-muted);margin-bottom:16px">'+(allOk?'All steps executed successfully.':'Some steps encountered issues.')+'</p>'+
            '<div class="card" style="padding:12px;margin-bottom:16px">'+
                (res.steps || []).map(function(s) {
                    var ok = s.success;
                    return '<div style="padding:6px 0;border-bottom:1px solid var(--border);display:flex;align-items:center;gap:8px;font-size:13px">'+
                        '<span style="color:'+(ok?'var(--success)':'var(--danger)')+'">'+(ok?'<span style="color:var(--success)">&#10003;</span>':'<span style="color:var(--danger)">&#10007;</span>')+'</span>'+
                        '<span style="font-weight:500">'+esc(s.step)+'</span>'+
                        (s.error ? '<span style="color:var(--danger);font-size:11px;margin-left:auto">'+esc(s.error.substring(0,60))+'</span>' : '')+
                    '</div>';
                }).join('') +
            '</div>'+
            '<div class="modal-actions">'+
                '<button class="btn btn-primary" onclick="closeModal();switchView(\'transactions\')">View Transactions</button>'+
                '<button class="btn btn-outline" onclick="closeModal()">Close</button></div>'
        );
    }
}

// ── Page Entry Point (called by app.js refreshView) ──────────────

function loadMockFlow() {
    // Reached from refreshView, which already checks the flag — this is the second
    // check so a direct call from the console renders the explanation, not the wizard.
    if (!mockSurfacesAvailable()) { renderMockUnavailable(); return; }
    renderLoading();
    const main = $('mainContent');
    if (!main) return;

    var isBuyer = state.activeRole === 'Buyer';

    main.innerHTML =
    '<div class="section-header"><h2>Mock Flow</h2><div class="subtitle">End-to-end testing wizard</div>'+
        '<div class="actions">'+
            '<button class="btn btn-sm btn-outline" onclick="loadMockFlow()">'+iconSvg('refresh')+' Refresh</button></div></div>'+

    '<div class="stats-grid" style="grid-template-columns:repeat(3,1fr);margin-bottom:20px">'+
        '<div class="stat-card dash-redesigned-card" style="cursor:pointer" onclick="showMockFlowWizard()">'+
            '<div class="dash-card-header"><div class="stat-icon purple">'+iconSvg('eye')+'</div><div class="stat-label">Step Wizard</div></div>'+
            '<div class="stat-value purple" style="font-size:16px">Guided Flow</div>'+
            '<div class="stat-sub">Step-by-step with progress bar</div></div>'+
        '<div class="stat-card dash-redesigned-card" style="cursor:pointer" onclick="runQuickMockFlow(false)">'+
            '<div class="dash-card-header"><div class="stat-icon green">'+iconSvg('check-circle')+'</div><div class="stat-label">Quick Flow</div></div>'+
            '<div class="stat-value green" style="font-size:16px">Happy Path</div>'+
            '<div class="stat-sub">Create → Fund → Dispatch → Confirm → Release</div></div>'+
        '<div class="stat-card dash-redesigned-card" style="cursor:pointer" onclick="runQuickMockFlow(true)">'+
            '<div class="dash-card-header"><div class="stat-icon yellow">'+iconSvg('alert-triangle')+'</div><div class="stat-label">Dispute Flow</div></div>'+
            '<div class="stat-value yellow" style="font-size:16px">Dispute Path</div>'+
            '<div class="stat-sub">Create → Fund → Dispatch → Dispute → Resolve → Return → Refund</div></div>'+
    '</div>'+

    '<div class="card" style="margin-bottom:16px">'+
        '<div class="card-title" style="display:flex;align-items:center;gap:8px">'+iconSvg('eye')+' Mock Actions Toggle</div>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:12px">Show or hide mock action buttons (M-Fund, M-Dispatch, etc.) on transaction rows for one-click testing.</p>'+
        '<button class="btn '+(state.showMockActions?'btn-warning':'btn-primary')+'" id="mockToggleBtn" onclick="mockToggleAction()">'+
            (state.showMockActions ? ' Hide Mock Actions' : ' Show Mock Actions')+
        '</button>'+
        '<span style="margin-left:12px;font-size:12px;color:var(--text-muted)">'+
            (state.showMockActions ? '<span style="color:var(--success)">&#10003;</span> Mock actions are visible on Transactions page' : '<span style="color:var(--danger)">&#10007;</span> Mock actions are hidden')+
        '</span>'+
    '</div>'+

    '<div class="card" style="margin-bottom:16px">'+
        '<div class="card-title">Quick Guide</div>'+
        '<div style="font-size:13px;color:var(--text-muted);line-height:1.8">'+
            '<p><strong>Step Wizard</strong> — Walks through each stage with prefilled data and guidance.</p>'+
            '<p><strong>Quick Flow (Happy Path)</strong> — One-click end-to-end flow: create → fund → dispatch → confirm → release.</p>'+
            '<p><strong>Quick Flow (Dispute Path)</strong> — Same as happy path but includes: dispute → resolve → return → refund.</p>'+
            '<p><strong>Mock Actions Toggle</strong> — Adds M-Fund, M-Dispatch, M-Confirm, M-Release buttons to transaction rows for quick actions.</p>'+
            '<p><strong>Role Switch</strong> — Use the sidebar role toggle to test as both Buyer and Seller. Each role sees only their relevant transactions.</p>'+
        '</div>'+
    '</div>'
    ;
}

// Toggle mock actions (with refresh)
function mockToggleAction() {
    toggleMockActions();
    loadMockFlow();
}

// ── Export functions globally ──────────────────────────────────────

Object.assign(window, {
    loadMockFlow, showMockFlowWizard, toggleMockActions, mockToggleAction, runQuickMockFlow,
    mfSetRole, mfCheckCounterparty, mfProceedToStep2, mfGoToStep,
    mfCreateTransaction, mfDoStep,
});

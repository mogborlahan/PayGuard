const fs = require('fs');
const path = require('path');

const filePath = path.resolve(__dirname, '..', 'src/PayGuard.AdminApi/wwwroot/admin/admin.js');
let content = fs.readFileSync(filePath, 'utf8');

// Find the static rider select and replace it with a dynamic one
var oldRiderSelect = '<select id=\"mockRider\" style=\"width:100%;font-size:13px;padding:8px\"><option value=\"\">Default Rider (Emeka Nwosu)</option></select>';

var newRiderSelect = '<select id=\"mockRider\" style=\"width:100%;font-size:13px;padding:8px\">' +
  '<option value=\"\">-- Select a mock rider --</option>' +
  '+(mockRiders.length > 0' +
    "? mockRiders.map(function(r) { return '<option value=\"'+escapeHtml(r.name)+'|'+escapeHtml(r.phone)+'\">'+escapeHtml(r.name)+' ('+escapeHtml(r.phone)+')</option>'; }).join('')" +
    ": '<option value=\"Emeka Nwosu|08051234569\">Emeka Nwosu (08051234569)</option>')" +
  '+</select>';

// Hmm, I can't use template literals in the string concatenation. Let me use a different approach.
// I need to build the rider options using JavaScript string concatenation, similar to the rest of the file.
// The issue is this HTML is inside a JavaScript template literal (backtick), and I'm using string concatenation (+) 
// which means I need to handle it differently.

// Actually, looking at the code more carefully, the loadMockMode function uses string concatenation (+) NOT template literals.
// So I can use the same approach.

// Let me read the exact block around the rider select
var idx = content.indexOf('id=\"mockRider\"');
if (idx === -1) {
  console.log('Could not find mockRider select');
  process.exit(1);
}

// Find the full select tag - from '<select' to '</select>'
var selectStart = content.lastIndexOf('<select', idx);
var selectEnd = content.indexOf('</select>', idx) + '</select>'.length;
var oldTag = content.substring(selectStart, selectEnd);
console.log('Found old select:', oldTag);

// Build the new dynamic select
var newTag = '<select id=\"mockRider\" style=\"width:100%;font-size:13px;padding:8px\">' +
  '<option value=\"\">-- Select a mock rider --</option>' +
  "' + (mockRiders.length > 0" +
  " ? mockRiders.map(function(r) { return '<option value=\\\\\"'+escapeHtml(r.name)+'|'+escapeHtml(r.phone)+'\\\\\">'+escapeHtml(r.name)+' ('+escapeHtml(r.phone)+')</option>'; }).join('')" +
  " : '<option value=\\\\\"Emeka Nwosu|08051234569\\\\\">Emeka Nwosu (08051234569)</option>') + '" +
  '</select>';

content = content.substring(0, selectStart) + newTag + content.substring(selectEnd);

fs.writeFileSync(filePath, content, 'utf8');
console.log('Rider dropdown fixed with dynamic population from status.riders');

// Validate syntax
const { execSync } = require('child_process');
try {
  execSync('node -c "' + filePath + '"', { stdio: 'pipe', encoding: 'utf8' });
  console.log('JS SYNTAX: VALID');
} catch (e) {
  var err = (e.stderr || e.stdout || e.message || '').toString();
  console.log('JS SYNTAX ERROR:', err.substring(0, 500));
}

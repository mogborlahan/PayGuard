const fs = require('fs');
const path = require('path');

const projectRoot = path.resolve(__dirname, '..');

// ── 1. Fix KycScreen ─────────────────────────────────────────────────

const kycPath = path.join(projectRoot, 'src/PayGuard.Mobile.RN/src/screens/KycScreen.tsx');
let c = fs.readFileSync(kycPath, 'utf8');

// Add resubmitDocId state variable after docSubmitting state
c = c.replace(
  "  const [docSubmitting, setDocSubmitting] = useState(false);",
  "  const [docSubmitting, setDocSubmitting] = useState(false);\n  const [resubmitDocId, setResubmitDocId] = useState<string | null>(null);"
);

// Replace handleSubmitDocument to handle resubmit flow
const oldSubmit = "  // Document submission handler\n  const handleSubmitDocument = useCallback(async () => {\n    if (!docUrl.trim()) {\n      Alert.alert('Error', 'Please enter a file URL');\n      return;\n    }\n    setDocSubmitting(true);\n    try {\n      await api.submitKycDocument(docType, docUrl.trim());\n      Alert.alert('Success', 'Document submitted for review');\n      setShowDocModal(false);\n      setDocUrl('');\n      loadStatus(true);\n    } catch (err: any) {\n      Alert.alert('Error', err.message || 'Failed to submit document');\n    } finally {\n      setDocSubmitting(false);\n    }\n  }, [docType, docUrl, loadStatus]);";

const newSubmit = "  // Document submission handler (handles both new and resubmit)\n  const handleSubmitDocument = useCallback(async () => {\n    if (!docUrl.trim()) {\n      Alert.alert('Error', 'Please enter a file URL');\n      return;\n    }\n    setDocSubmitting(true);\n    try {\n      if (resubmitDocId) {\n        await api.resubmitKycDocument(resubmitDocId, docType, docUrl.trim());\n      } else {\n        await api.submitKycDocument(docType, docUrl.trim());\n      }\n      Alert.alert('Success', 'Document ' + (resubmitDocId ? 'resubmitted' : 'submitted') + ' for review');\n      setShowDocModal(false);\n      setDocUrl('');\n      setResubmitDocId(null);\n      loadStatus(true);\n    } catch (err: any) {\n      Alert.alert('Error', err.message || 'Failed to submit document');\n    } finally {\n      setDocSubmitting(false);\n    }\n  }, [docType, docUrl, resubmitDocId, loadStatus]);";

c = c.replace(oldSubmit, newSubmit);

// Remove the dead handleResubmitDocument callback
const oldResubmit = "\n  // Handle resubmit rejected document\n  const handleResubmitDocument = useCallback(async (doc: KycDocument) => {\n    if (!docUrl.trim()) {\n      Alert.alert('Error', 'Please enter a new file URL');\n      return;\n    }\n    setDocSubmitting(true);\n    try {\n      await api.resubmitKycDocument(doc.id, doc.documentType, docUrl.trim());\n      Alert.alert('Success', 'Document resubmitted for review');\n      setShowDocModal(false);\n      setDocUrl('');\n      loadStatus(true);\n    } catch (err: any) {\n      Alert.alert('Error', err.message || 'Failed to resubmit document');\n    } finally {\n      setDocSubmitting(false);\n    }\n  }, [docUrl, loadStatus]);\n\n";

c = c.replace(oldResubmit, "\n");

// Update the "Resubmit" button in document list to set resubmitDocId
c = c.replace(
  "                    onPress={() => { setDocType(doc.documentType); setDocUrl(''); setShowDocModal(true); }}",
  "                    onPress={() => { setDocType(doc.documentType); setDocUrl(''); setResubmitDocId(doc.id); setShowDocModal(true); }}"
);

// Update the document card's "submit new" onPress to clear resubmitDocId
c = c.replace(
  "        onPress={() => { setDocType('Identification'); setDocUrl(''); setShowDocModal(true); }}",
  "        onPress={() => { setDocType('Identification'); setDocUrl(''); setResubmitDocId(null); setShowDocModal(true); }}"
);

// Update modal cancel to also clear resubmitDocId
c = c.replace(
  "              <TouchableOpacity style={styles.cancelBtn} onPress={() => { setShowDocModal(false); setDocUrl(''); }}>",
  "              <TouchableOpacity style={styles.cancelBtn} onPress={() => { setShowDocModal(false); setDocUrl(''); setResubmitDocId(null); }}>"
);

fs.writeFileSync(kycPath, c);
console.log('1/2 KycScreen dead code fixed');

// ── 2. Fix EscrowCreationScreen ──────────────────────────────────────

const escrowPath = path.join(projectRoot, 'src/PayGuard.Mobile.RN/src/screens/EscrowCreationScreen.tsx');
let e = fs.readFileSync(escrowPath, 'utf8');

// Remove unused DOC_TYPES constant
e = e.replace(
  "const DOC_TYPES = ['Identification', 'ProofOfAddress', 'Selfie', 'Other'];\n\n",
  ""
);

fs.writeFileSync(escrowPath, e);
console.log('2/2 EscrowCreationScreen dead code removed');

console.log('\nAll fixes applied!');

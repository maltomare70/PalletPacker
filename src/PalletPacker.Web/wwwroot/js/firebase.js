// Integrazione Firebase (Analytics), caricata sia dalla home (/) sia dall'applicazione (/app/).
// La configurazione web di Firebase non è segreta: identifica il progetto, l'accesso ai dati
// si protegge con le regole di sicurezza di Firebase.
// Altri SDK disponibili: https://firebase.google.com/docs/web/setup#available-libraries
//
// Google Analytics usa cookie non tecnici: parte solo dopo il consenso dato nel banner cookie
// (GDPR / linee guida del Garante). La scelta resta in localStorage; senza scelta il banner
// si ripresenta a ogni visita. window.openCookiePreferences() riapre il banner.
import { initializeApp } from "https://www.gstatic.com/firebasejs/13.5.0/firebase-app.js";

// Per Firebase JS SDK v7.20.0 e successive, measurementId è facoltativo
const firebaseConfig = {
  apiKey: "AIzaSyDgGQVhxQ6dgHVFPSZqgRHtQEujgD3eV68",
  authDomain: "palletpacker-335d6.firebaseapp.com",
  projectId: "palletpacker-335d6",
  storageBucket: "palletpacker-335d6.firebasestorage.app",
  messagingSenderId: "467001532456",
  appId: "1:467001532456:web:ef9fa233d43ffec3ac151d",
  measurementId: "G-WRC8TKFKSR"
};

export const app = initializeApp(firebaseConfig);

const CONSENT_KEY = "pp-cookie-consent"; // "granted" | "denied"
let analytics = null;

async function startAnalytics() {
  if (analytics) return analytics;
  const { getAnalytics } = await import("https://www.gstatic.com/firebasejs/13.5.0/firebase-analytics.js");
  analytics = getAnalytics(app);
  return analytics;
}

function readConsent() {
  try { return localStorage.getItem(CONSENT_KEY); } catch { return null; }
}

function saveConsent(value) {
  try { localStorage.setItem(CONSENT_KEY, value); } catch { /* storage non disponibile */ }
}

// Cancella i cookie di Google Analytics (_ga, _ga_XXXX) se il consenso viene revocato.
function clearAnalyticsCookies() {
  const host = location.hostname;
  const domains = ["", host, "." + host, "." + host.split(".").slice(-2).join(".")];
  for (const c of document.cookie.split(";")) {
    const name = c.split("=")[0].trim();
    if (!name.startsWith("_ga")) continue;
    for (const d of domains) {
      document.cookie = `${name}=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/` + (d ? `; domain=${d}` : "");
    }
  }
}

const STYLE = `
.pp-cookie {
  position: fixed; left: 16px; right: 16px; bottom: 16px; z-index: 10000;
  max-width: 720px; margin: 0 auto; padding: 16px 18px;
  display: flex; flex-wrap: wrap; align-items: center; gap: 12px 18px;
  background: #0f172a; color: #e5edf7; border: 1px solid #22304a; border-radius: 12px;
  box-shadow: 0 8px 28px rgba(0, 0, 0, .28);
  font: 14px/1.5 "Segoe UI", system-ui, -apple-system, Roboto, "Helvetica Neue", Arial, sans-serif;
}
.pp-cookie p { margin: 0; flex: 1 1 320px; }
.pp-cookie-actions { display: flex; gap: 8px; margin-left: auto; }
.pp-cookie button {
  font: inherit; font-weight: 600; padding: 8px 16px; border-radius: 8px; cursor: pointer;
  border: 1px solid #2dd4bf;
}
.pp-cookie a { color: #5eead4; white-space: nowrap; }
.pp-cookie .pp-accept { background: #2dd4bf; color: #0f172a; }
.pp-cookie .pp-reject { background: transparent; color: #e5edf7; border-color: #526077; }
.pp-cookie button:focus-visible { outline: 2px solid #5eead4; outline-offset: 2px; }
@media print { .pp-cookie { display: none !important; } }
`;

function showBanner() {
  if (document.querySelector(".pp-cookie")) return;

  if (!document.getElementById("pp-cookie-style")) {
    const style = document.createElement("style");
    style.id = "pp-cookie-style";
    style.textContent = STYLE;
    document.head.appendChild(style);
  }

  const banner = document.createElement("div");
  banner.className = "pp-cookie";
  banner.setAttribute("role", "dialog");
  banner.setAttribute("aria-live", "polite");
  banner.setAttribute("aria-label", "Informativa sui cookie");
  banner.innerHTML = `
    <p>Questo sito usa cookie tecnici necessari al funzionamento e, solo con il tuo consenso,
       cookie di analisi di Google Analytics per raccogliere statistiche anonime sull'uso del sito.
       Puoi accettarli o rifiutarli; la scelta si può cambiare in qualsiasi momento.
       <a href="/privacy.html">Informativa privacy e cookie</a></p>
    <div class="pp-cookie-actions">
      <button type="button" class="pp-reject">Rifiuta</button>
      <button type="button" class="pp-accept">Accetta</button>
    </div>`;

  banner.querySelector(".pp-accept").addEventListener("click", () => {
    saveConsent("granted");
    banner.remove();
    startAnalytics();
  });
  banner.querySelector(".pp-reject").addEventListener("click", () => {
    const wasGranted = readConsent() === "granted";
    saveConsent("denied");
    clearAnalyticsCookies();
    banner.remove();
    // Se Analytics era già attivo, si ricarica la pagina per fermarlo.
    if (wasGranted && analytics) location.reload();
  });

  document.body.appendChild(banner);
}

window.openCookiePreferences = showBanner;

function init() {
  const consent = readConsent();
  if (consent === "granted") startAnalytics();
  else if (consent !== "denied") showBanner();
}

if (document.body) init();
else document.addEventListener("DOMContentLoaded", init, { once: true });

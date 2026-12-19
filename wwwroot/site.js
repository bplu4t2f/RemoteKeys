const keyContainer = document.querySelector("#keys");
const statusMessage = document.querySelector("#status");
const keyLabels = {
  MEDIAPLAYPAUSE: "Play/Pause",
  MEDIASTOP: "Stop",
  MEDIANEXT: "Next",
  MEDIAPREVIOUS: "Previous",
  VOLUMEUP: "Volume Up",
  VOLUMEDOWN: "Volume Down",
  VOLUMEMUTE: "Mute"
};

async function loadKeys() {
  try {
    const response = await fetch("/api/keys");
    if (!response.ok) {
      throw new Error(`Server returned ${response.status}`);
    }

    const keys = await response.json();
    keyContainer.replaceChildren(...keys.map(createKeyButton));
    statusMessage.textContent = keys.length ? "Ready." : "No keys are configured.";
  } catch (error) {
    statusMessage.textContent = `Could not load keys: ${error.message}`;
  }
}

function createKeyButton(key) {
  const button = document.createElement("button");
  button.type = "button";
  button.textContent = getKeyLabel(key);
  button.addEventListener("click", () => sendKey(key, button));
  return button;
}

function getKeyLabel(key) {
  return keyLabels[key] ?? key;
}

async function sendKey(key, button) {
  button.disabled = true;
  const label = getKeyLabel(key);
  statusMessage.textContent = `Sending ${label}…`;

  try {
    const response = await fetch(`/api/keys/${encodeURIComponent(key)}`, {
      method: "POST",
      headers: { "X-Requested-With": "fetch" }
    });
    if (!response.ok) {
      throw new Error(`Server returned ${response.status}`);
    }

    statusMessage.textContent = `${label} sent.`;
  } catch (error) {
    statusMessage.textContent = `Could not send ${label}: ${error.message}`;
  } finally {
    button.disabled = false;
  }
}

loadKeys();

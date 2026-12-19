const keyContainer = document.querySelector("#keys");
const statusMessage = document.querySelector("#status");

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
  button.textContent = key;
  button.addEventListener("click", () => sendKey(key, button));
  return button;
}

async function sendKey(key, button) {
  button.disabled = true;
  statusMessage.textContent = `Sending ${key}…`;

  try {
    const response = await fetch(`/api/keys/${encodeURIComponent(key)}`, {
      method: "POST",
      headers: { "X-Requested-With": "fetch" }
    });
    if (!response.ok) {
      throw new Error(`Server returned ${response.status}`);
    }

    statusMessage.textContent = `${key} sent.`;
  } catch (error) {
    statusMessage.textContent = `Could not send ${key}: ${error.message}`;
  } finally {
    button.disabled = false;
  }
}

loadKeys();

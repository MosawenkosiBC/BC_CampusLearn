(() => {
    const modal = document.getElementById("compensation-filter-modal");
    if (!modal) return;
    const period = modal.querySelector("[data-compensation-period]");
    const dates = modal.querySelector("[data-compensation-custom-dates]");
    const updateDates = () => {
        const custom = period.value === "custom";
        dates.hidden = !custom;
        dates.querySelectorAll("input").forEach(input => {
            input.disabled = !custom;
            input.required = custom;
        });
    };
    period.addEventListener("change", updateDates);
    updateDates();
    if (modal.dataset.openOnLoad === "true" && window.bootstrap)
        bootstrap.Modal.getOrCreateInstance(modal).show();

    const downloadModal = document.getElementById("compensation-download-modal");
    if (!downloadModal || !window.bootstrap) return;

    const downloadForm = downloadModal.querySelector("form");
    const settingsModal = document.getElementById("compensation-export-settings-modal");
    const settingsForm = settingsModal.querySelector("form");
    const hashDisplay = settingsForm.querySelector("[name='FullExportHash']");
    const downloadHashDisplay = downloadForm.elements.namedItem(hashDisplay.name);
    const hashDisplayKey = "compensation-excel:FullExportHash";
    try {
        const saved = window.sessionStorage.getItem(hashDisplayKey);
        if (saved === "true" || saved === "false") downloadHashDisplay.value = saved;
    } catch {
        // The setting still works on this page if browser storage is unavailable.
    }
    settingsModal.addEventListener("show.bs.modal", () => {
        hashDisplay.value = downloadHashDisplay.value.toLowerCase();
    });
    settingsForm.addEventListener("submit", (event) => {
        event.preventDefault();
        downloadHashDisplay.value = hashDisplay.value;
        try {
            window.sessionStorage.setItem(hashDisplayKey, hashDisplay.value);
        } catch {
            // The download form already holds the selected value.
        }
        bootstrap.Modal.getOrCreateInstance(settingsModal).hide();
    });

    const paymentDate = downloadForm.querySelector("[name='PaymentDate']");
    const paymentDateError = document.getElementById("compensation-payment-date-error");
    const setDateError = (message) => {
        paymentDateError.textContent = message;
        paymentDate.setAttribute("aria-invalid", message ? "true" : "false");
    };

    paymentDate.addEventListener("input", () => {
        const value = paymentDate.value;
        const digits = value.replace(/\D/g, "").slice(0, 8);
        const formatted = [digits.slice(0, 2), digits.slice(2, 4), digits.slice(4)]
            .filter(Boolean).join("-");
        if (value !== formatted) {
            const digitsBeforeCaret = value.slice(0, paymentDate.selectionStart).replace(/\D/g, "").length;
            const caret = digitsBeforeCaret + (digitsBeforeCaret > 2 ? 1 : 0) + (digitsBeforeCaret > 4 ? 1 : 0);
            paymentDate.value = formatted;
            paymentDate.setSelectionRange(caret, caret);
        }
        setDateError("");
    });

    downloadForm.querySelector("[data-compensation-use-today]").addEventListener("click", () => {
        const dateParts = new Intl.DateTimeFormat("en-GB", {
            timeZone: "Africa/Johannesburg",
            day: "2-digit",
            month: "2-digit",
            year: "numeric"
        }).formatToParts(new Date());
        const parts = Object.fromEntries(dateParts.map(({ type, value }) => [type, value]));
        paymentDate.value = `${parts.day}-${parts.month}-${parts.year}`;
        setDateError("");
        paymentDate.focus();
    });

    let openingAfterDownloadRequest = downloadModal.dataset.openOnLoad === "true";
    downloadModal.addEventListener("show.bs.modal", () => {
        if (!openingAfterDownloadRequest) setDateError("");
        openingAfterDownloadRequest = false;
    });
    downloadModal.addEventListener("shown.bs.modal", () => paymentDate.focus());
    downloadForm.addEventListener("submit", (event) => {
        const match = /^(\d{2})-(\d{2})-(\d{4})$/.exec(paymentDate.value);
        let isValid = false;
        if (match && match[3] !== "0000") {
            const [, day, month, year] = match;
            const isoDate = `${year}-${month}-${day}`;
            const date = new Date(`${isoDate}T00:00:00Z`);
            isValid = !Number.isNaN(date.getTime()) && date.toISOString().slice(0, 10) === isoDate;
        }
        if (!isValid) {
            event.preventDefault();
            setDateError("Enter a valid payment date, for example 15-10-2026.");
            paymentDate.focus();
            return;
        }
        bootstrap.Modal.getOrCreateInstance(downloadModal).hide();
    });
    if (openingAfterDownloadRequest)
        bootstrap.Modal.getOrCreateInstance(downloadModal).show();
})();

// The Estimate button beside a form's mileage: fetches the page's Estimate handler (?handler=Estimate&date=) for the
// vehicle's mileage on the date, fills it in, ticks the "mileage estimated" box and says what it went by.
// Used by the service and expense forms.
function mileageEstimate({ date, mileage, button, basis, estimated }) {
    const showBasis = text => basis.firstElementChild.textContent = text;
    const enable = () => button.disabled = !date.value;
    date.addEventListener('input', enable);
    date.addEventListener('change', enable);
    enable();
    button.addEventListener('click', async () => {
        button.disabled = true;
        try {
            const url = new URL(location.pathname, location.origin);
            url.search = new URLSearchParams({ handler: 'Estimate', date: date.value });
            const response = await fetch(url, { headers: { Accept: 'application/json' } });
            if (!response.ok) throw new Error(response.statusText);
            const result = await response.json();
            if (result.mileage != null) {
                mileage.value = result.mileage;
                mileage.dispatchEvent(new Event('change', { bubbles: true }));
                estimated.checked = true;
                showBasis(`Estimated: ${result.basis} Check it before saving.`);
            } else {
                showBasis(result.basis);
            }
        } catch {
            showBasis("Couldn't estimate the mileage just now.");
        } finally {
            enable();
        }
    });
    mileage.addEventListener('input', () => showBasis(''));
}

const QR_CODE_SIDE_PIXELS = 150;

window.addEventListener("load", () => {
    const uri = document.getElementById("qrCodeData").dataset.url;
    new QRCode(document.getElementById("qrCode"),
        {
            text: uri,
            width: QR_CODE_SIDE_PIXELS,
            height: QR_CODE_SIDE_PIXELS
        });
});
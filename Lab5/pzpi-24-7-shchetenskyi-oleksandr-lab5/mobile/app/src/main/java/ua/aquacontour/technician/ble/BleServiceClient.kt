package ua.aquacontour.technician.ble

import android.annotation.SuppressLint
import android.bluetooth.BluetoothAdapter
import android.bluetooth.BluetoothDevice
import android.bluetooth.BluetoothGatt
import android.bluetooth.BluetoothGattCallback
import android.bluetooth.BluetoothGattCharacteristic
import android.bluetooth.BluetoothGattDescriptor
import android.bluetooth.BluetoothManager
import android.bluetooth.BluetoothProfile
import android.bluetooth.le.ScanCallback
import android.bluetooth.le.ScanFilter
import android.bluetooth.le.ScanResult
import android.bluetooth.le.ScanSettings
import android.content.Context
import android.os.ParcelUuid
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withTimeout
import ua.aquacontour.technician.domain.LineProtocol
import ua.aquacontour.technician.domain.ReplyAssembler
import java.util.UUID

data class FoundDevice(val name: String, val address: String, val rssi: Int)

sealed interface BleState {
    data object Idle : BleState
    data object Scanning : BleState
    data object Connecting : BleState
    data class Connected(val name: String) : BleState
    data class Failed(val reason: Reason) : BleState
}

enum class Reason { Unavailable, ConnectFailed, ServiceMissing, Disconnected }

/**
 * Сервісний режим пристрою через BLE: пошук за UUID сервісу, підключення, обмін текстовими
 * рядками консолі. Дозволи Bluetooth перевіряє екран перед викликом методів.
 */
@SuppressLint("MissingPermission")
class BleServiceClient(private val context: Context) {
    companion object {
        val SERVICE: UUID = UUID.fromString("6E400001-B5A3-F393-E0A9-E50E24DCCA9E")
        val RX: UUID = UUID.fromString("6E400002-B5A3-F393-E0A9-E50E24DCCA9E")
        val TX: UUID = UUID.fromString("6E400003-B5A3-F393-E0A9-E50E24DCCA9E")
        private val CCCD: UUID = UUID.fromString("00002902-0000-1000-8000-00805f9b34fb")
    }

    private val adapter: BluetoothAdapter? =
        (context.getSystemService(Context.BLUETOOTH_SERVICE) as? BluetoothManager)?.adapter

    private val _state = MutableStateFlow<BleState>(BleState.Idle)
    val state: StateFlow<BleState> = _state.asStateFlow()
    private val _devices = MutableStateFlow<List<FoundDevice>>(emptyList())
    val devices: StateFlow<List<FoundDevice>> = _devices.asStateFlow()

    private var gatt: BluetoothGatt? = null
    private var rx: BluetoothGattCharacteristic? = null
    private val assembler = ReplyAssembler()
    private val replies = Channel<String>(Channel.UNLIMITED)
    private val writeMutex = Mutex()
    private var writeDone: CompletableDeferred<Boolean>? = null
    private var deviceName: String = ""

    val available: Boolean get() = adapter != null && adapter.isEnabled

    private val scanCallback = object : ScanCallback() {
        override fun onScanResult(callbackType: Int, result: ScanResult) {
            val name = result.scanRecord?.deviceName ?: result.device.name ?: return
            val found = FoundDevice(name, result.device.address, result.rssi)
            _devices.value = (_devices.value.filter { it.address != found.address } + found)
                .sortedByDescending { it.rssi }
        }

        override fun onScanFailed(errorCode: Int) {
            _state.value = BleState.Failed(Reason.Unavailable)
        }
    }

    fun startScan() {
        val scanner = adapter?.takeIf { it.isEnabled }?.bluetoothLeScanner
        if (scanner == null) {
            _state.value = BleState.Failed(Reason.Unavailable)
            return
        }
        _devices.value = emptyList()
        val filter = ScanFilter.Builder().setServiceUuid(ParcelUuid(SERVICE)).build()
        val settings = ScanSettings.Builder().setScanMode(ScanSettings.SCAN_MODE_LOW_LATENCY).build()
        scanner.startScan(listOf(filter), settings, scanCallback)
        _state.value = BleState.Scanning
    }

    fun stopScan() {
        adapter?.bluetoothLeScanner?.stopScan(scanCallback)
        if (_state.value == BleState.Scanning) _state.value = BleState.Idle
    }

    fun connect(address: String, name: String) {
        stopScan()
        val device: BluetoothDevice = adapter?.getRemoteDevice(address) ?: run {
            _state.value = BleState.Failed(Reason.Unavailable)
            return
        }
        deviceName = name
        assembler.reset()
        _state.value = BleState.Connecting
        gatt = device.connectGatt(context, false, gattCallback, BluetoothDevice.TRANSPORT_LE)
    }

    fun disconnect() {
        gatt?.disconnect()
        gatt?.close()
        gatt = null
        rx = null
        _state.value = BleState.Idle
    }

    /**
     * Надсилає один рядок консолі й чекає на повну відповідь (до байта EOT).
     * Повертає null, якщо відповіді не було за відведений час.
     */
    suspend fun send(line: String, timeoutMs: Long = 10_000): String? = writeMutex.withLock {
        val characteristic = rx ?: return@withLock null
        val connection = gatt ?: return@withLock null
        while (replies.tryReceive().isSuccess) { /* відкидаємо застарілі відповіді */ }
        try {
            withTimeout(timeoutMs) {
                for (chunk in LineProtocol.chunks(line)) {
                    val done = CompletableDeferred<Boolean>()
                    writeDone = done
                    characteristic.writeType = BluetoothGattCharacteristic.WRITE_TYPE_DEFAULT
                    @Suppress("DEPRECATION")
                    characteristic.value = chunk
                    @Suppress("DEPRECATION")
                    if (!connection.writeCharacteristic(characteristic) || !done.await()) return@withTimeout null
                }
                replies.receive()
            }
        } catch (e: Exception) {
            null
        }
    }

    private val gattCallback = object : BluetoothGattCallback() {
        override fun onConnectionStateChange(g: BluetoothGatt, status: Int, newState: Int) {
            if (newState == BluetoothProfile.STATE_CONNECTED && status == BluetoothGatt.GATT_SUCCESS) {
                g.requestMtu(185)
            } else {
                val wasConnected = _state.value is BleState.Connected
                g.close()
                if (gatt === g) gatt = null
                rx = null
                _state.value = BleState.Failed(if (wasConnected) Reason.Disconnected else Reason.ConnectFailed)
            }
        }

        override fun onMtuChanged(g: BluetoothGatt, mtu: Int, status: Int) {
            g.discoverServices()
        }

        override fun onServicesDiscovered(g: BluetoothGatt, status: Int) {
            val service = g.getService(SERVICE)
            val tx = service?.getCharacteristic(TX)
            val write = service?.getCharacteristic(RX)
            if (service == null || tx == null || write == null) {
                _state.value = BleState.Failed(Reason.ServiceMissing)
                g.disconnect()
                return
            }
            rx = write
            g.setCharacteristicNotification(tx, true)
            val descriptor = tx.getDescriptor(CCCD)
            @Suppress("DEPRECATION")
            descriptor.value = BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE
            @Suppress("DEPRECATION")
            g.writeDescriptor(descriptor)
        }

        override fun onDescriptorWrite(g: BluetoothGatt, descriptor: BluetoothGattDescriptor, status: Int) {
            _state.value = if (status == BluetoothGatt.GATT_SUCCESS) BleState.Connected(deviceName)
            else BleState.Failed(Reason.ConnectFailed)
        }

        override fun onCharacteristicWrite(g: BluetoothGatt, c: BluetoothGattCharacteristic, status: Int) {
            writeDone?.complete(status == BluetoothGatt.GATT_SUCCESS)
        }

        @Suppress("DEPRECATION", "OVERRIDE_DEPRECATION")
        override fun onCharacteristicChanged(g: BluetoothGatt, c: BluetoothGattCharacteristic) {
            c.value?.let(::deliver)
        }

        override fun onCharacteristicChanged(g: BluetoothGatt, c: BluetoothGattCharacteristic, value: ByteArray) {
            deliver(value)
        }
    }

    private fun deliver(bytes: ByteArray) {
        assembler.feed(bytes).forEach { replies.trySend(it) }
    }
}

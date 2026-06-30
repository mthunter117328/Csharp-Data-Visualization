namespace ModbusSim.Core;

/// <summary>
/// Which side of the Modbus TCP conversation a simulated device plays.
/// Real PLCs are usually a Slave (Server) and real HMIs are usually a
/// Master (Client), but either simulator can be switched to either role
/// so this tool can stand in for whichever side is missing.
/// </summary>
public enum DeviceRole
{
    /// <summary>Modbus TCP client: connects out to a remote device and polls/writes it.</summary>
    Master,

    /// <summary>Modbus TCP server: listens for a connection and exposes local registers/coils.</summary>
    Slave
}

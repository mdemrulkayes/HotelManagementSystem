using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Business.Core;
using Business.Rooms;
using Business.Shared;
using Common.Contracts.Rooms;
using Common.Contracts.Shared;
using DataAccess.Data;
using Microsoft.EntityFrameworkCore;

namespace Business.Persistence
{
    public class HotelRepository: IHotelRepository
    {
        private readonly CoreDbContext _context;
        public HotelRepository(CoreDbContext context)
        {
            _context = context;
        }

        public async Task<HotelRoomDTO> CreateHotelRoom(HotelRoomRequestDTO hotelRoom)
        {
            var room = new HotelRoom();
            hotelRoom.ApplyTo(room);
            room.CreatedBy = hotelRoom.UserId;
            room.CreatedDate = DateTime.UtcNow;
            var addedHotelRoom = await _context.HotelRooms.AddAsync(room);
            await _context.SaveChangesAsync();

            return addedHotelRoom.Entity.ToDto();
        }

        public async Task<HotelRoomDTO> UpdateHotelRoom(int roomId, HotelRoomRequestDTO hotelRoom)
        {
            var room = await _context.HotelRooms.FindAsync(roomId)
                ?? throw new AppException(ErrorCodes.NotFound, "Room details not found");
            hotelRoom.ApplyTo(room);
            room.UpdatedBy = hotelRoom.UserId;
            room.UpdatedDate = DateTime.UtcNow;
            var updatedRoom = _context.HotelRooms.Update(room);
            await _context.SaveChangesAsync();

            return updatedRoom.Entity.ToDto();
        }

        public async Task<int> DeleteHotelRoom(int roomId, string userId)
        {
            var roomDetails = await _context.HotelRooms.FindAsync(roomId);
            if (roomDetails != null)
            {
                roomDetails.IsDeleted = true;
                roomDetails.DeletedBy = userId;
                roomDetails.DeletedDate = DateTime.UtcNow;
                
                _context.HotelRooms.Update(roomDetails);
                return await _context.SaveChangesAsync();
            }

            return 0;
        }

        public async Task<IEnumerable<HotelRoomDTO>> GetAllHotelRooms()
        {
            var rooms = await _context.HotelRooms
                .Include(x => x.HotelRoomImages)
                .Where(x => x.IsActive && !x.IsDeleted).ToListAsync();
            return rooms.Select(x => x.ToDto()).ToList();
        }

        public async Task<HotelRoomDTO?> GetHotelRoom(int roomId)
        {
            var roomData = await _context.HotelRooms
                .Include(x => x.HotelRoomImages).FirstOrDefaultAsync(x => x.Id == roomId && x.IsActive);

            return roomData?.ToDto();
        }

        public async Task<bool> MarkAsBooked(int roomId)
        {
            var roomData = await _context.HotelRooms
                .Include(x => x.HotelRoomImages).FirstOrDefaultAsync(x => x.Id == roomId);

            if (roomData == null)
            {
                return false;
            }

            roomData.IsBooked = true;
            var updateRoomDetails = _context.HotelRooms.Update(roomData);
            await _context.SaveChangesAsync();

            return true;
        }

        public async Task<HotelRoomDTO?> IsSameNameRoomAlreadyExists(string name)
        {
            var roomDetails =
                await _context.HotelRooms.FirstOrDefaultAsync(x => x.Name.ToLower().Trim() == name.ToLower().Trim() && !x.IsDeleted);
            
            return roomDetails?.ToDto();
        }
    }
}

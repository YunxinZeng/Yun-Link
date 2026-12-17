// SPDX-License-Identifier: GPL-3.0-only
// Foundation 92e8a850. AndroidDesk bindings in tools/import_media.py
    int frame_nr = 1;

    bool requested_idr_frame=true;
    while(output.running()) {
      if (output.idr()) {
        requested_idr_frame = true;
        output.take();
      }

      if(!acquire(requested_idr_frame))return;
      if(!available)continue;
      auto frame_index=frame_nr++;
      bool force_idr=requested_idr_frame;
      auto result = encoder->encode_frame(frame_index, force_idr);
      force_idr = false;

      if(result.data.empty())return;
      requested_idr_frame=false;
      output.submit(frame_index,result.idr,result.data.data(),result.data.size(),timestamp);
    }
